// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes where a run is in its life.</summary>
internal enum RunPhase
{
    /// <summary>The run waits for the node to have spare capacity.</summary>
    Queued = 0,

    /// <summary>The agent process is starting.</summary>
    Starting = 1,

    /// <summary>The agent is working.</summary>
    Running = 2,

    /// <summary>The agent waits for a person to answer an approval.</summary>
    AwaitingApproval = 3,

    /// <summary>The agent finished its turn.</summary>
    Completed = 4,

    /// <summary>The run ended with an error.</summary>
    Failed = 5,

    /// <summary>The run was stopped on request.</summary>
    Cancelled = 6,

    /// <summary>Waiting for the active agents to reach a safe stopping point.</summary>
    Pausing = 7,

    /// <summary>The work is held until the user resumes or stops it.</summary>
    Paused = 8,
}
