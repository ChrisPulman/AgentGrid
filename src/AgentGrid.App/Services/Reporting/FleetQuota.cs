// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Services.Reporting;

/// <summary>Builds account capacity without adding repeated observations together.</summary>
internal static class FleetQuota
{
    /// <summary>The latest supported Unix reset timestamp.</summary>
    private const long MaximumReset = 253_402_300_799;

    /// <summary>The default freshness interval.</summary>
    private const int FreshMinutes = 15;

    /// <summary>The maximum identity length.</summary>
    private const int MaximumName = 256;

    /// <summary>The maximum provenance length.</summary>
    private const int MaximumSource = 1024;

    /// <summary>A completely used quota.</summary>
    private const int FullPercent = 100;

    /// <summary>Converts published node usage; independent installations remain separate unless explicitly mapped.</summary>
    /// <param name="nodes">The nodes currently known to the master.</param>
    /// <param name="observedAt">When the snapshot was received.</param>
    /// <param name="overrides">Explicit shared account mappings.</param>
    /// <returns>The provider quota observations.</returns>
    internal static QuotaSample[] FromNodes(
        IEnumerable<NodeViewModel> nodes,
        DateTimeOffset observedAt,
        IReadOnlyList<QuotaPoolOverride>? overrides = null)
    {
        List<QuotaSample> samples = [];
        foreach (var node in nodes)
        {
            var pool = FindPool(node, overrides);

            foreach (var window in node.Agent.Usage)
            {
                DateTimeOffset? reset = window.ResetsAt is > 0 and <= MaximumReset
                    ? DateTimeOffset.FromUnixTimeSeconds(window.ResetsAt)
                    : null;
                samples.Add(new()
                {
                    PoolId = pool,
                    LocalLabel = pool == $"{node.HostId:N}/{node.InstallationId}" ? node.HostName : string.Empty,
                    Window = window.Name,
                    Provider = node.Agent.Kind.ToString(),
                    Source = node.FullName,
                    ObservedAt = observedAt,
                    ResetsAt = reset,
                    UsedPercent = window.Percent,
                    IsPartial = node.Agent.IsPartial,
                    IsStale = node.Summary == "Host offline",
                });
            }

            if (node.Agent.Usage.Length == 0)
            {
                samples.Add(new()
                {
                    PoolId = pool,
                    LocalLabel = pool == $"{node.HostId:N}/{node.InstallationId}" ? node.HostName : string.Empty,
                    Window = "Unknown",
                    Provider = node.Agent.Kind.ToString(),
                    Source = node.FullName,
                    ObservedAt = observedAt,
                    IsPartial = true,
                    IsStale = node.Summary == "Host offline",
                });
            }
        }

        return [.. samples];
    }

    /// <summary>Selects the latest observation per pool and window, retaining stale and unknown states.</summary>
    /// <param name="samples">The observations.</param>
    /// <param name="now">The evaluation time.</param>
    /// <param name="staleAfter">The maximum age; fifteen minutes by default.</param>
    /// <returns>Readable account rows.</returns>
    internal static FleetQuotaRow[] Aggregate(IEnumerable<QuotaSample?> samples, DateTimeOffset now, TimeSpan? staleAfter = null)
    {
        var age = staleAfter ?? TimeSpan.FromMinutes(FreshMinutes);
        Dictionary<(string Pool, string Window), QuotaSample> latest = [];
        foreach (var sample in samples)
        {
            if (sample is null || !IsValid(sample))
            {
                continue;
            }

            var key = (sample.PoolId, sample.Window);
            if (!latest.TryGetValue(key, out var previous) || IsNewer(sample, previous))
            {
                latest[key] = sample;
            }
        }

        List<FleetQuotaRow> rows = [];
        foreach (var sample in latest.Values)
        {
            rows.Add(Describe(sample, now, age));
        }

        rows.Sort(static (left, right) =>
        {
            var pool = StringComparer.Ordinal.Compare(left.PoolId, right.PoolId);
            return pool != 0 ? pool : StringComparer.Ordinal.Compare(left.Window, right.Window);
        });
        return [.. rows];
    }

    /// <summary>Checks bounded text and numeric fields before accepting imported observations.</summary>
    /// <param name="sample">The observation.</param>
    /// <returns>Whether it is structurally valid.</returns>
    internal static bool IsValid(QuotaSample sample) => HasValidText(sample)
        && sample.ObservedAt != default && sample.UsedPercent is not (< 0 or > FullPercent)
        && sample.Used is not < 0 && sample.Limit is not <= 0;

    /// <summary>Checks required identity and bounded provenance text.</summary>
    /// <param name="sample">The observation.</param>
    /// <returns>Whether all text fields are valid.</returns>
    private static bool HasValidText(QuotaSample sample) => !string.IsNullOrWhiteSpace(sample.PoolId)
        && sample.PoolId.Length <= MaximumName && !string.IsNullOrWhiteSpace(sample.Window)
        && sample.Window.Length <= MaximumName && sample.Provider is { Length: <= MaximumName }
        && sample.Source is { Length: <= MaximumSource };

    /// <summary>Computes a percentage without overflowing untrusted decimal values.</summary>
    /// <param name="sample">The validated observation.</param>
    /// <returns>The used percentage, or unknown.</returns>
    private static decimal? Percent(QuotaSample sample)
    {
        if (sample.UsedPercent is { } percent)
        {
            return percent;
        }

        if (sample.Used is not { } used || sample.Limit is not { } limit)
        {
            return null;
        }

        return used >= limit ? FullPercent : used / limit * FullPercent;
    }

    /// <summary>Resolves explicitly shared account identity.</summary>
    /// <param name="node">The installed agent.</param>
    /// <param name="overrides">The explicit mappings.</param>
    /// <returns>The shared pool or isolated installation identity.</returns>
    private static string FindPool(NodeViewModel node, IReadOnlyList<QuotaPoolOverride>? overrides)
    {
        if (overrides is not null)
        {
            foreach (var item in overrides)
            {
                if (item.HostId == node.HostId && item.InstallationId == node.InstallationId && !string.IsNullOrWhiteSpace(item.PoolId))
                {
                    return item.PoolId;
                }
            }
        }

        return $"{node.HostId:N}/{node.InstallationId}";
    }

    /// <summary>Chooses the latest observation, taking the higher usage on equal timestamps.</summary>
    /// <param name="sample">The candidate.</param>
    /// <param name="previous">The previously selected observation.</param>
    /// <returns>Whether to replace the previous observation.</returns>
    private static bool IsNewer(QuotaSample sample, QuotaSample previous) => sample.ObservedAt > previous.ObservedAt
        || (sample.ObservedAt == previous.ObservedAt && (Percent(sample) ?? -1) > (Percent(previous) ?? -1));

    /// <summary>Formats quality and provenance for a selected observation.</summary>
    /// <param name="sample">The observation.</param>
    /// <param name="now">The evaluation time.</param>
    /// <param name="maximumAge">The freshness bound.</param>
    /// <returns>The display row.</returns>
    private static FleetQuotaRow Describe(QuotaSample sample, DateTimeOffset now, TimeSpan maximumAge)
    {
        var stale = IsStale(sample, now, maximumAge);
        var percent = Percent(sample);
        var usage = percent?.ToString("0.##", CultureInfo.InvariantCulture) is { } value ? $"{value}% used" : "Usage unknown";
        var quality = stale ? "; stale" : string.Empty;
        quality += sample.IsPartial || percent is null ? "; partial" : string.Empty;
        var observed = sample.ObservedAt.ToString("u", CultureInfo.InvariantCulture);
        var reset = sample.ResetsAt?.ToString("u", CultureInfo.InvariantCulture) ?? "unknown";
        var label = sample.LocalLabel.Length > 0 ? sample.LocalLabel : sample.PoolId;
        var details = $"{sample.Provider}   ·   {label}   ·   {sample.Window}   ·   {usage}{quality}\n"
            + $"{sample.Source}   ·   observed {observed}   ·   resets {reset}";
        return new(
            sample.PoolId,
            sample.Window,
            percent,
            sample.ObservedAt,
            sample.ResetsAt,
            stale,
            sample.IsPartial || percent is null,
            details);
    }

    /// <summary>Checks source quality, snapshot age and expired reset windows.</summary>
    /// <param name="sample">The observation.</param>
    /// <param name="now">The evaluation time.</param>
    /// <param name="maximumAge">The freshness interval.</param>
    /// <returns>Whether the observation is stale.</returns>
    private static bool IsStale(QuotaSample sample, DateTimeOffset now, TimeSpan maximumAge) =>
        sample.IsStale || sample.ObservedAt > now || now - sample.ObservedAt > maximumAge || sample.ResetsAt <= now;
}
