// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Durable cursor and task history for a workflow.</summary>
/// <param name="Id">Run identifier.</param>
/// <param name="Name">Display name.</param>
/// <param name="Template">Pinned execution scope.</param>
/// <param name="Steps">The plan.</param>
/// <param name="Index">Current step.</param>
/// <param name="Phase">Current checkpoint.</param>
/// <param name="Due">Earliest start.</param>
/// <param name="ChildId">Current child.</param>
/// <param name="Events">Transition log.</param>
/// <param name="Detail">Current status.</param>
internal sealed record WorkflowRun(
    Guid Id,
    string Name,
    TaskRequest Template,
    WorkflowStep[] Steps,
    int Index,
    string Phase,
    DateTimeOffset Due,
    Guid ChildId,
    WorkflowEvent[] Events,
    string Detail)
{
    /// <summary>Gets the outcome to restore after cleanup.</summary>
    public string Outcome { get; init; } = "Completed";

    /// <summary>Gets whether cancellation of this specific child must be retried on reconnect.</summary>
    public bool StopRequested { get; init; }

    /// <summary>Gets the number of retries used on this step.</summary>
    public int Attempt { get; init; }
}
