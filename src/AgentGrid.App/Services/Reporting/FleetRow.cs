// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>A historical fleet bucket. Estimates cover priced reports only; missing cache is charged as uncached input.</summary>
/// <param name="Year">UTC start year.</param>
/// <param name="Month">UTC start month, or zero for a year.</param>
/// <param name="ProjectId">Project identity.</param>
/// <param name="Project">Project display name.</param>
/// <param name="Agent">Agent identifier.</param>
/// <param name="Model">Model identifier.</param>
/// <param name="HostId">Host identity.</param>
/// <param name="Host">Host display name.</param>
/// <param name="InstallationId">Installation identity.</param>
/// <param name="Runs">Distinct physical runs.</param>
/// <param name="Finished">Finished physical runs.</param>
/// <param name="Reports">Runs with complete input and output reports.</param>
/// <param name="MissingCache">Complete reports missing cache counts.</param>
/// <param name="InputTokens">Bounded total input count.</param>
/// <param name="OutputTokens">Bounded total output count.</param>
/// <param name="CachedInputTokens">Bounded known cached input count.</param>
/// <param name="CacheEligibleInputTokens">Input counts for reports with known cache.</param>
/// <param name="EstimatedUsd">Explicit-rate estimate, or null without a priced report.</param>
/// <param name="UnpricedRuns">Complete reports without explicit model pricing.</param>
internal sealed record FleetRow(
    int Year,
    int Month,
    Guid ProjectId,
    string Project,
    string Agent,
    string Model,
    Guid HostId,
    string Host,
    string InstallationId,
    int Runs,
    int Finished,
    int Reports,
    int MissingCache,
    long InputTokens,
    long OutputTokens,
    long CachedInputTokens,
    long CacheEligibleInputTokens,
    decimal? EstimatedUsd,
    int UnpricedRuns)
{
    /// <summary>Gets the reports whose counters or estimates were clipped to representable bounds.</summary>
    internal int PartialReports { get; init; }
}
