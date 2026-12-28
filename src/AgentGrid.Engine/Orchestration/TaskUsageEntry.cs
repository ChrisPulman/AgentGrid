// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>A cumulative provider report for one physical attempt, retained through handover.</summary>
/// <param name="RunId">The physical run identity.</param>
/// <param name="HostId">The host that performed the work.</param>
/// <param name="InstallationId">The installed agent.</param>
/// <param name="Started">When the attempt was assigned.</param>
/// <param name="Reported">When cumulative usage last changed or first became available.</param>
/// <param name="Usage">Provider reported usage, or null when unavailable.</param>
/// <param name="IsFinished">Whether the attempt ended.</param>
internal sealed record TaskUsageEntry(Guid RunId, Guid HostId, string InstallationId, DateTimeOffset Started, DateTimeOffset? Reported, RunUsage? Usage, bool IsFinished)
{
    /// <summary>Gets the model requested when this attempt was assigned.</summary>
    public string Model { get; init; } = string.Empty;

    /// <summary>Gets the display name of the installed agent.</summary>
    public string AgentName { get; init; } = string.Empty;
}
