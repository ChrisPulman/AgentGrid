// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Attribution and enforcement independent of any connected Master.</summary>
internal static class TaskUsage
{
    /// <summary>The token count used by explicit provider rates.</summary>
    private const decimal TokensPerMillion = 1_000_000;

    /// <summary>Registers or updates a physical run without counting replayed cumulative reports twice.</summary>
    /// <param name="entries">The durable ledger.</param>
    /// <param name="runId">The physical run.</param>
    /// <param name="node">The executing node.</param>
    /// <param name="now">The clock.</param>
    /// <param name="usage">The latest cumulative report.</param>
    /// <param name="finished">Whether the attempt ended.</param>
    /// <returns>Whether the ledger changed.</returns>
    /// <exception cref="InvalidDataException">A run identity changed host or installed agent.</exception>
    internal static bool Record(List<TaskUsageEntry> entries, Guid runId, NodeProfile node, DateTimeOffset now, RunUsage? usage = null, bool finished = false)
    {
        var index = entries.FindIndex(item => item.RunId == runId);
        var entry = index < 0 ? new TaskUsageEntry(runId, node.HostId, node.InstallationId, now, null, null, false) { AgentName = node.Name, Model = node.Model } : entries[index];
        if (entry.HostId != node.HostId || entry.InstallationId != node.InstallationId)
        {
            throw new InvalidDataException("A usage run cannot change its host or agent.");
        }

        if (usage is { InputTokens: >= 0, OutputTokens: >= 0 } report)
        {
            var previous = entry.Usage.GetValueOrDefault();
            var next = Combine(previous, report);
            if (entry.Usage != next)
            {
                entry = entry with { Usage = next, Reported = now };
            }
        }

        entry = entry with { IsFinished = entry.IsFinished || finished };
        if (index < 0)
        {
            entries.Add(entry);
            return true;
        }

        if (entries[index] == entry)
        {
            return false;
        }

        entries[index] = entry;
        return true;
    }

    /// <summary>Totals only available provider reports, optionally for one host or installed agent.</summary>
    /// <param name="entries">The task ledger.</param>
    /// <param name="host">An optional host filter.</param>
    /// <param name="agent">An optional installed agent filter.</param>
    /// <returns>The reported lower bound, without substituting zero for missing reports.</returns>
    internal static RunUsage? Reported(IEnumerable<TaskUsageEntry> entries, Guid? host = null, string? agent = null)
    {
        RunUsage? total = null;
        foreach (var entry in entries)
        {
            if (entry.Usage is not { } usage || !Matches(entry, host, agent))
            {
                continue;
            }

            var before = total.GetValueOrDefault();
            var cached = total is null ? usage.CachedInputTokens : null;
            if (before.CachedInputTokens is { } first && usage.CachedInputTokens is { } second)
            {
                cached = Add(first, second);
            }

            total = new(Add(before.InputTokens, usage.InputTokens), Add(before.OutputTokens, usage.OutputTokens), cached);
        }

        return total;
    }

    /// <summary>Estimates a cost only from explicit prices and available reported tokens.</summary>
    /// <param name="usage">Reported tokens.</param>
    /// <param name="budget">Explicit prices.</param>
    /// <returns>The estimate, or null when unavailable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static decimal? Estimate(RunUsage? usage, TaskBudget budget) => usage is { } value && budget.HasPrices
        ? (value.InputTokens * budget.InputPricePerMillion!.Value / TokensPerMillion) + (value.OutputTokens * budget.OutputPricePerMillion!.Value / TokensPerMillion)
        : null;

    /// <summary>Checks limits and missing telemetry. A pause always takes priority over a warning.</summary>
    /// <param name="entries">The ledger.</param>
    /// <param name="budget">The policy, or null for unbounded work.</param>
    /// <param name="now">The clock.</param>
    /// <returns>A pause reason and a warning reason.</returns>
    internal static (string Pause, string Warning) Evaluate(List<TaskUsageEntry> entries, TaskBudget? budget, DateTimeOffset now)
    {
        if (budget is null)
        {
            return (string.Empty, string.Empty);
        }

        if (!budget.IsValid)
        {
            return ("Budget configuration is invalid. Correct the task budget before continuing.", string.Empty);
        }

        var usage = Reported(entries);
        var tokens = usage is { } value ? Add(value.InputTokens, value.OutputTokens) : 0;
        var cost = Estimate(usage, budget);
        if (IsThresholdReached(tokens, cost, budget.PauseTokens, budget.PauseCost))
        {
            return ("Task budget pause threshold reached. Review reported usage and estimated cost before continuing.", string.Empty);
        }

        if (HasMissingTelemetry(entries, budget.TelemetryTimeoutSeconds, now))
        {
            return ("Task usage telemetry is missing or delayed. Work is paused until usage can be reviewed.", string.Empty);
        }

        return (string.Empty, IsThresholdReached(tokens, cost, budget.WarnTokens, budget.WarnCost)
            ? "Task budget warning threshold reached. Reported usage is a lower bound when telemetry is unavailable."
            : string.Empty);
    }

    /// <summary>Describes reported lower bounds separately from estimates and absent data.</summary>
    /// <param name="entries">The task ledger.</param>
    /// <param name="budget">Explicit prices, if configured.</param>
    /// <param name="hostName">Resolves friendly host names.</param>
    /// <returns>The accessible task usage summary.</returns>
    internal static string Describe(List<TaskUsageEntry> entries, TaskBudget? budget, Func<Guid, string>? hostName = null)
    {
        var usage = Reported(entries);
        var text = new StringBuilder(usage is { } value
            ? string.Create(CultureInfo.InvariantCulture, $"Reported input {value.InputTokens} tokens and output {value.OutputTokens} tokens.")
            : "Reported task usage unavailable.");
        _ = text.Append(CultureInfo.InvariantCulture, $" Unavailable reports {CountMissing(entries)} of {entries.Count} attempts.")
            .Append(DescribeCost(usage, budget))
            .Append(DescribeBudget(budget));
        var groups = new Dictionary<(Guid Host, string Agent), List<TaskUsageEntry>>();
        foreach (var entry in entries)
        {
            var key = (entry.HostId, entry.InstallationId);
            ref var group = ref CollectionsMarshal.GetValueRefOrAddDefault(groups, key, out _);
            (group ??= []).Add(entry);
        }

        foreach (var group in groups.Values)
        {
            _ = text.Append(DescribeAgent(group, hostName));
        }

        return text.ToString();
    }

    /// <summary>Combines cumulative counters without inventing cache readings for a newer report.</summary>
    /// <param name="previous">Last known counters.</param>
    /// <param name="report">Incoming report.</param>
    /// <returns>The current high water marks.</returns>
    private static RunUsage Combine(in RunUsage previous, in RunUsage report)
    {
        var cached = report.InputTokens > previous.InputTokens || report.OutputTokens > previous.OutputTokens ? null : previous.CachedInputTokens;
        if (report.CachedInputTokens is >= 0)
        {
            cached = Math.Max(previous.CachedInputTokens.GetValueOrDefault(), report.CachedInputTokens.Value);
        }

        return new(Math.Max(previous.InputTokens, report.InputTokens), Math.Max(previous.OutputTokens, report.OutputTokens), cached);
    }

    /// <summary>Describes one installed agent on one host.</summary>
    /// <param name="group">The attempts belonging to this agent.</param>
    /// <param name="hostName">Finds the friendly host name.</param>
    /// <returns>The attributed usage row.</returns>
    private static string DescribeAgent(List<TaskUsageEntry> group, Func<Guid, string>? hostName)
    {
        var first = group[0];
        var total = Reported(group);
        var host = hostName?.Invoke(first.HostId) ?? first.HostId.ToString("N");
        var agent = first.AgentName.Length > 0 ? first.AgentName : first.InstallationId;
        var report = total is { } tokens
            ? string.Create(CultureInfo.InvariantCulture, $"reported input {tokens.InputTokens}, output {tokens.OutputTokens}")
            : "reported usage unavailable";
        return string.Create(CultureInfo.InvariantCulture, $"\n{agent} on {host} — {report}, unavailable attempts {CountMissing(group)}.");
    }

    /// <summary>Labels explicit estimates separately from provider reports.</summary>
    /// <param name="usage">Available reported tokens.</param>
    /// <param name="budget">The explicit rates.</param>
    /// <returns>The estimate or an unavailable label.</returns>
    private static string DescribeCost(RunUsage? usage, TaskBudget? budget)
    {
        var cost = budget is not null ? Estimate(usage, budget) : null;
        return cost is { } amount
            ? string.Create(CultureInfo.InvariantCulture, $" Estimated cost {amount:0.######} {budget!.Currency}. Uses supplied rates, excludes unreported usage.")
            : " Estimated cost unavailable. No complete explicit prices or reported usage.";
    }

    /// <summary>Shows the policy that the active orchestrator is enforcing.</summary>
    /// <param name="budget">The optional policy.</param>
    /// <returns>The current thresholds and telemetry behavior.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string DescribeBudget(TaskBudget? budget) => budget is null
        ? " No task budget configured."
        : string.Create(CultureInfo.InvariantCulture, $"\nBudget warning {budget.WarnTokens} reported tokens, pause {budget.PauseTokens} reported tokens.")
        + string.Create(CultureInfo.InvariantCulture, $" Estimated cost warning {budget.WarnCost}, pause {budget.PauseCost} {budget.Currency}.")
        + string.Create(CultureInfo.InvariantCulture, $" Telemetry grace {budget.TelemetryTimeoutSeconds} seconds. Zero disables a threshold.");

    /// <summary>Counts attempts without provider reports.</summary>
    /// <param name="entries">The attempts.</param>
    /// <returns>The unavailable count.</returns>
    private static int CountMissing(List<TaskUsageEntry> entries)
    {
        var missing = 0;
        foreach (var entry in entries)
        {
            missing += entry.Usage is null ? 1 : 0;
        }

        return missing;
    }

    /// <summary>Filters host and installed agent attribution.</summary>
    /// <param name="entry">The physical attempt.</param>
    /// <param name="host">The optional host.</param>
    /// <param name="agent">The optional installation.</param>
    /// <returns>Whether the attempt belongs in the total.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Matches(TaskUsageEntry entry, Guid? host, string? agent) =>
        (host is null || entry.HostId == host) && (agent is null || entry.InstallationId == agent);

    /// <summary>Checks the independent token and estimated cost thresholds.</summary>
    /// <param name="tokens">The reported token total.</param>
    /// <param name="cost">The optional estimated cost.</param>
    /// <param name="tokenLimit">The token threshold.</param>
    /// <param name="costLimit">The cost threshold.</param>
    /// <returns>Whether either configured threshold is reached.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsThresholdReached(long tokens, decimal? cost, long tokenLimit, decimal costLimit) =>
        (tokenLimit > 0 && tokens >= tokenLimit) || (costLimit > 0 && cost >= costLimit);

    /// <summary>Finds unresolved or active attempts with no recent changed report.</summary>
    /// <param name="entries">The physical attempts.</param>
    /// <param name="seconds">The allowed delay.</param>
    /// <param name="now">The clock.</param>
    /// <returns>Whether a report is missing beyond the grace period.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasMissingTelemetry(List<TaskUsageEntry> entries, int seconds, DateTimeOffset now) => seconds > 0
        && entries.Exists(entry => (!entry.IsFinished || entry.Usage is null) && now - (entry.Reported ?? entry.Started) >= TimeSpan.FromSeconds(seconds));

    /// <summary>Saturates totals rather than wrapping a very large provider count.</summary>
    /// <param name="first">The accumulated total.</param>
    /// <param name="second">The next report.</param>
    /// <returns>The saturating sum.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Add(long first, long second) => first > long.MaxValue - second ? long.MaxValue : first + second;
}
