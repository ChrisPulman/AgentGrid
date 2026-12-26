// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes how much an agent may do without asking, ordered from least to most access.</summary>
internal enum PermissionLevel
{
    /// <summary>The agent can read and plan but cannot change anything.</summary>
    ReadOnly = 0,

    /// <summary>The agent asks before it edits files or runs commands.</summary>
    Supervised = 1,

    /// <summary>The agent works in the workspace without asking. Only what the agent itself wants a person to decide is passed on.</summary>
    AutoEdit = 2,

    /// <summary>The agent never asks.</summary>
    Full = 3,
}
