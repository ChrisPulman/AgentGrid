// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>States how far a sub-task is.</summary>
internal enum SubTaskPhase
{
    /// <summary>It waits for a node or for another sub-task.</summary>
    Pending = 0,

    /// <summary>A node works on it.</summary>
    Running = 1,

    /// <summary>It is finished.</summary>
    Done = 2,

    /// <summary>No node could finish it.</summary>
    Failed = 3,
}
