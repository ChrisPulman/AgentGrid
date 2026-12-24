// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Names what a host can report about a task.</summary>
internal enum FeedKind
{
    /// <summary>The list of runs and tasks.</summary>
    Runs = 0,

    /// <summary>A sub-task was handed out.</summary>
    Lane = 1,

    /// <summary>The phase changed.</summary>
    Phase = 2,

    /// <summary>Text for the user.</summary>
    Answer = 3,

    /// <summary>What the agent thinks.</summary>
    Reasoning = 4,

    /// <summary>The agent uses a tool.</summary>
    Activity = 5,

    /// <summary>The agent asks for approval.</summary>
    Approval = 6,

    /// <summary>A question was answered.</summary>
    Resolved = 7,

    /// <summary>The agent's conversation is known.</summary>
    Session = 8,

    /// <summary>The usage changed.</summary>
    Usage = 9,

    /// <summary>The agent is still at work.</summary>
    Progress = 10,
}
