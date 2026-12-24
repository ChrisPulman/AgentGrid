// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is a task that this host continues when its leader is lost.</summary>
/// <param name="state">The last known state.</param>
/// <param name="contactAt">When the leader was last known to work, as a timestamp.</param>
internal sealed class StandbyTask(TaskState state, long contactAt)
{
    /// <summary>Gets the last known state.</summary>
    public TaskState State => state;

    /// <summary>Gets or sets when the leader was last known to work, as a timestamp.</summary>
    public long ContactAt { get; set; } = contactAt;
}
