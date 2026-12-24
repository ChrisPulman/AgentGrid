// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Says what a tool of an agent does, as far as access is concerned.</summary>
internal enum AcpToolKind
{
    /// <summary>Anything else, such as a tool of an MCP server.</summary>
    Other = 0,

    /// <summary>It reads or searches files.</summary>
    Read = 1,

    /// <summary>It changes, moves or deletes files.</summary>
    Edit = 2,

    /// <summary>It runs a command.</summary>
    Command = 3,
}
