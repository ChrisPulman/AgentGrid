// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Aggregates cumulative provider reports once per physical run.</summary>
internal static class FleetUsage
{
    /// <summary>The token count represented by a model rate.</summary>
    private const decimal RateUnit = 1_000_000M;

    /// <summary>Groups run history by UTC start period and fleet dimensions.</summary>
    /// <param name="samples">Historical cumulative reports.</param>
    /// <param name="rates">Explicit model prices in USD per million tokens.</param>
    /// <param name="year">The UTC year, or zero for every year.</param>
    /// <param name="monthly">Whether to separate months.</param>
    /// <returns>Stable ordered summary rows.</returns>
    internal static FleetRow[] Summarize(IEnumerable<UsageSample> samples, IEnumerable<ModelRate> rates, int year, bool monthly)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(rates);
        var prices = Prices(rates);
        var rows = new Dictionary<Bucket, FleetRow>();
        foreach (var sample in Latest(samples).Values)
        {
            var started = sample.Started.UtcDateTime;
            if (year != 0 && started.Year != year)
            {
                continue;
            }

            var key = new Bucket(started.Year, monthly ? started.Month : 0, sample.ProjectId, sample.Agent, sample.Model, sample.HostId, sample.InstallationId);
            if (!rows.TryGetValue(key, out var row))
            {
                row = Empty(key, sample);
            }

            rows[key] = Accumulate(row, sample, prices);
        }

        var result = new FleetRow[rows.Count];
        rows.Values.CopyTo(result, 0);
        Array.Sort(result, Compare);
        return result;
    }

    /// <summary>Keeps one cumulative report per physical run.</summary>
    /// <param name="samples">Historical reports.</param>
    /// <returns>The latest report for each run.</returns>
    private static Dictionary<Guid, UsageSample> Latest(IEnumerable<UsageSample> samples)
    {
        var latest = new Dictionary<Guid, UsageSample>();
        foreach (var sample in samples)
        {
            if (!latest.TryGetValue(sample.RunId, out var previous))
            {
                latest[sample.RunId] = sample;
                continue;
            }

            var timestamp = sample.Reported ?? DateTimeOffset.MinValue;
            var earlier = previous.Reported ?? DateTimeOffset.MinValue;
            latest[sample.RunId] = (timestamp >= earlier ? sample : previous) with { Finished = sample.Finished || previous.Finished };
        }

        return latest;
    }

    /// <summary>Indexes valid explicit rates.</summary>
    /// <param name="rates">Candidate model rates.</param>
    /// <returns>Case-insensitive model rates.</returns>
    private static Dictionary<string, ModelRate> Prices(IEnumerable<ModelRate> rates)
    {
        var prices = new Dictionary<string, ModelRate>(StringComparer.OrdinalIgnoreCase);
        foreach (var rate in rates)
        {
            if (rate.Input >= 0 && rate.Output >= 0 && rate.Cached >= 0)
            {
                prices[rate.Model] = rate;
            }
        }

        return prices;
    }

    /// <summary>Creates a bucket without reported usage.</summary>
    /// <param name="key">Stable dimensions.</param>
    /// <param name="sample">Display labels.</param>
    /// <returns>An empty summary.</returns>
    private static FleetRow Empty(in Bucket key, UsageSample sample) =>
        new(
            key.Year,
            key.Month,
            key.ProjectId,
            sample.Project,
            key.Agent,
            key.Model,
            key.HostId,
            sample.Host,
            key.InstallationId,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            null,
            0);

    /// <summary>Adds one run and any complete reported counters.</summary>
    /// <param name="row">Previous summary.</param>
    /// <param name="sample">Latest run report.</param>
    /// <param name="prices">Explicit model rates.</param>
    /// <returns>The updated summary.</returns>
    private static FleetRow Accumulate(FleetRow row, UsageSample sample, Dictionary<string, ModelRate> prices)
    {
        row = row with { Runs = row.Runs + 1, Finished = row.Finished + (sample.Finished ? 1 : 0) };
        if (!sample.Reported.HasValue || sample.InputTokens is not >= 0 || sample.OutputTokens is not >= 0)
        {
            return row;
        }

        var input = sample.InputTokens.Value;
        var output = sample.OutputTokens.Value;
        var knownCache = sample.CachedInputTokens is >= 0;
        var cached = knownCache ? Math.Min(input, sample.CachedInputTokens.GetValueOrDefault()) : 0;
        var partial = sample.CachedInputTokens > input;
        row = row with
        {
            Reports = row.Reports + 1,
            MissingCache = row.MissingCache + (knownCache ? 0 : 1),
            InputTokens = Add(row.InputTokens, input, ref partial),
            OutputTokens = Add(row.OutputTokens, output, ref partial),
            CachedInputTokens = Add(row.CachedInputTokens, cached, ref partial),
            CacheEligibleInputTokens = Add(row.CacheEligibleInputTokens, knownCache ? input : 0, ref partial),
        };
        row = Estimate(row, sample, prices, cached, ref partial);
        return row with { PartialReports = row.PartialReports + (partial ? 1 : 0) };
    }

    /// <summary>Estimates a report using explicit prices, retaining missing-price coverage.</summary>
    /// <param name="row">Previous summary.</param>
    /// <param name="sample">Reported model and counters.</param>
    /// <param name="prices">Explicit rates.</param>
    /// <param name="cached">Cached input tokens.</param>
    /// <param name="partial">Whether arithmetic clipped a value.</param>
    /// <returns>The updated estimate.</returns>
    private static FleetRow Estimate(FleetRow row, UsageSample sample, Dictionary<string, ModelRate> prices, long cached, ref bool partial)
    {
        if (!prices.TryGetValue(sample.Model, out var rate))
        {
            return row with { UnpricedRuns = row.UnpricedRuns + 1 };
        }

        try
        {
            var input = sample.InputTokens.GetValueOrDefault();
            var output = sample.OutputTokens.GetValueOrDefault();
            var cost = (((input - cached) / RateUnit) * rate.Input)
                + ((output / RateUnit) * rate.Output) + ((cached / RateUnit) * rate.Cached);
            return row with { EstimatedUsd = (row.EstimatedUsd ?? 0) + cost };
        }
        catch (OverflowException)
        {
            partial = true;
            return row with { EstimatedUsd = decimal.MaxValue };
        }
    }

    /// <summary>Adds nonnegative telemetry counters without wrapping.</summary>
    /// <param name="left">Previous total.</param>
    /// <param name="right">Additional count.</param>
    /// <param name="partial">Whether the sum clipped.</param>
    /// <returns>The bounded sum.</returns>
    private static long Add(long left, long right, ref bool partial)
    {
        if (left > long.MaxValue - right)
        {
            partial = true;
            return long.MaxValue;
        }

        return left + right;
    }

    /// <summary>Compares grouping dimensions for reproducible presentation.</summary>
    /// <param name="left">First row.</param>
    /// <param name="right">Second row.</param>
    /// <returns>The ordering.</returns>
    private static int Compare(FleetRow left, FleetRow right)
    {
        var result = left.Year.CompareTo(right.Year);
        if (result == 0)
        {
            result = left.Month.CompareTo(right.Month);
        }

        if (result == 0)
        {
            result = left.ProjectId.CompareTo(right.ProjectId);
        }

        if (result == 0)
        {
            result = string.CompareOrdinal(left.Agent, right.Agent);
        }

        if (result == 0)
        {
            result = string.CompareOrdinal(left.Model, right.Model);
        }

        if (result == 0)
        {
            result = left.HostId.CompareTo(right.HostId);
        }

        if (result == 0)
        {
            result = string.CompareOrdinal(left.InstallationId, right.InstallationId);
        }

        return result;
    }

    /// <summary>Stable dimensions independent of display names.</summary>
    /// <param name="Year">UTC start year.</param>
    /// <param name="Month">UTC month, or zero.</param>
    /// <param name="ProjectId">Project identity.</param>
    /// <param name="Agent">Agent identifier.</param>
    /// <param name="Model">Model identifier.</param>
    /// <param name="HostId">Host identity.</param>
    /// <param name="InstallationId">Installation identity.</param>
    private readonly record struct Bucket(int Year, int Month, Guid ProjectId, string Agent, string Model, Guid HostId, string InstallationId);
}
