// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>States why an orchestrator stops working on a task before it has an answer.</summary>
internal enum TaskEnd
{
    /// <summary>It was not stopped.</summary>
    None = 0,

    /// <summary>The user cancelled the task.</summary>
    Cancelled = 1,

    /// <summary>Another orchestrator leads the task now.</summary>
    TakenOver = 2,

    /// <summary>This host is stopping and continues later.</summary>
    Suspended = 3,
}
