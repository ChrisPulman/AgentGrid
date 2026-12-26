// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Orders the cards of a task. What needs attention or is at work comes first.</summary>
internal enum LaneGroup
{
    /// <summary>The agent waits for the user.</summary>
    Asking = 0,

    /// <summary>The agent works.</summary>
    Working = 1,

    /// <summary>The agent has not begun.</summary>
    Waiting = 2,

    /// <summary>The agent is done.</summary>
    Finished = 3,
}
