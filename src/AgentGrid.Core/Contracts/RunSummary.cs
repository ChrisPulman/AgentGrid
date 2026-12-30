// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a run or task that a host remembers.</summary>
/// <param name="RunId">The run or task.</param>
/// <param name="IsTask">Whether an orchestrator leads it.</param>
/// <param name="LogId">Which record of the events it is. A host that was restarted starts a new one, and its events are numbered from one again.</param>
/// <param name="Epoch">How often the task has changed hands. The highest number is in charge.</param>
/// <param name="Phase">The current phase.</param>
/// <param name="Prompt">What was asked.</param>
internal sealed record RunSummary(
    Guid RunId,
    bool IsTask,
    Guid LogId,
    int Epoch,
    RunPhase Phase,
    string Prompt)
{
    /// <summary>Gets the project it belongs to, or <see langword="null"/> when there is none or the host does not say.</summary>
    public ProjectInfo? Project { get; init; }

    /// <summary>Gets the node that leads the task now and its host, or an empty string when the host does not say.</summary>
    public string Leader { get; init; } = string.Empty;

    /// <summary>Gets the requested emulator or automatic host selection, without device access.</summary>
    public TaskDevice? Device { get; init; }

    /// <summary>Gets the owner's most recent live choice, independent of the original constraint.</summary>
    public TaskDevice? ConfirmedDevice { get; init; }

    /// <summary>Gets the current leader identity when available from the host.</summary>
    public LeaderRoute? Route { get; init; }

    /// <summary>Gets the task whose conversation it goes on with, or an empty identifier.</summary>
    public Guid PreviousId { get; init; }

    /// <summary>Gets the source turn of an independent branch, without continuing its queue or session.</summary>
    public Guid BranchSourceId { get; init; }

    /// <summary>Gets the queued or scheduled task it carries out, or an empty identifier.</summary>
    public Guid OrderId { get; init; }
}
