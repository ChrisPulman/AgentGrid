// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Names the kinds of entries in a transcript.</summary>
internal enum ItemKind
{
    /// <summary>What the user or the orchestrator asked for.</summary>
    Prompt = 0,

    /// <summary>A paragraph of the answer.</summary>
    Answer = 1,

    /// <summary>A heading of the answer.</summary>
    Heading = 2,

    /// <summary>Code in the answer.</summary>
    Code = 3,

    /// <summary>What the agent thinks.</summary>
    Reasoning = 4,

    /// <summary>A tool the agent uses.</summary>
    Activity = 5,

    /// <summary>A message of AgentGrid.</summary>
    Note = 6,

    /// <summary>What the user has written while the task works.</summary>
    Message = 7,
}
