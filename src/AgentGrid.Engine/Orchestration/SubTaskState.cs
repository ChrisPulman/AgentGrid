// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Holds one sub-task of a plan.</summary>
internal sealed class SubTaskState
{
    /// <summary>Gets the planner's estimate in minutes, or zero for an older plan.</summary>
    public int EstimatedMinutes { get; init; }

    /// <summary>Gets a value indicating whether the orchestrator considers a cheaper model suitable for this step.</summary>
    public bool UseLowerCostModel { get; init; }

    /// <summary>Gets the orchestrator's name for the sub-task.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets a short title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the instructions.</summary>
    public string Prompt { get; init; } = string.Empty;

    /// <summary>Gets the node the orchestrator asked for, or <see langword="null"/> for any.</summary>
    public NodeProfile? Preferred { get; init; }

    /// <summary>Gets the sub-tasks that must finish first.</summary>
    public string[] After { get; init; } = [];

    /// <summary>Gets the skills and MCP servers the node should use where it has them.</summary>
    public string[] Tools { get; init; } = [];

    /// <summary>Gets or sets the state of the project the node started from.</summary>
    public string Commit { get; set; } = string.Empty;

    /// <summary>Gets or sets how far the sub-task is.</summary>
    public SubTaskPhase Phase { get; set; }

    /// <summary>Gets or sets the node that works on it or finished it.</summary>
    public NodeProfile? Worker { get; set; }

    /// <summary>Gets or sets the run on that node.</summary>
    public Guid RunId { get; set; }

    /// <summary>Gets or sets how often an agent has failed at it.</summary>
    public int Failures { get; set; }

    /// <summary>Gets the nodes that failed at it.</summary>
    public List<NodeProfile> Excluded { get; init; } = [];

    /// <summary>Gets or sets the answer, or why it failed.</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>Gets or sets screened public progress retained after an account limit.</summary>
    public string RecoveryContext { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the next assignment replaces an exhausted account.</summary>
    public bool IsUsageRetry { get; set; }

    /// <summary>Gets or sets a value indicating whether the orchestrator has seen the result.</summary>
    public bool IsReported { get; set; }

    /// <summary>Gets or sets when it could first start, or <see langword="null"/> while it cannot.</summary>
    [JsonIgnore]
    public long? OpenSince { get; set; }

    /// <summary>Gets a value indicating whether nothing more will happen to it.</summary>
    [JsonIgnore]
    public bool IsClosed => Phase is SubTaskPhase.Done or SubTaskPhase.Failed;

    /// <summary>Checks that replacing an account on the same host preserves its selected access and workspace.</summary>
    /// <param name="candidate">The selected replacement profile.</param>
    /// <param name="state">The task's project mapping.</param>
    /// <returns>Whether the replacement respects the original workspace and permissions.</returns>
    internal bool CanRetryOn(NodeProfile candidate, TaskState state) => !IsUsageRetry || Worker is not { } previous
        || previous.HostId != candidate.HostId || previous.IsSameNode(candidate)
        || (candidate.Permission <= previous.Permission
            && string.Equals(state.FindFolder(previous), state.FindFolder(candidate), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>Gets the latest safe start, reserving a minute for handoff and allowing 15 minutes for an unspecified duration.</summary>
    /// <param name="worker">The actual candidate.</param>
    /// <param name="now">The scheduling instant.</param>
    /// <returns>No deadline for an unrestricted node, or a past deadline when the window is closed.</returns>
    internal DateTimeOffset? StartBy(NodeProfile worker, DateTimeOffset now)
    {
        if (worker.Availability is not { } schedule)
        {
            return null;
        }

        const int DefaultMinutes = 15;
        var minutes = EstimatedMinutes > 0 ? EstimatedMinutes : DefaultMinutes;
        return schedule.AvailableUntil(now) is { } end && (end - now).TotalMinutes >= minutes + 1D
            ? end.AddMinutes(-1D - minutes)
            : DateTimeOffset.MinValue;
    }
}
