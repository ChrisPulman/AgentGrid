// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>The local bytes belonging to one retained turn.</summary>
internal sealed record CheckpointRecord
{
    /// <summary>Gets the public description.</summary>
    public TurnCheckpoint Turn { get; init; } = new();

    /// <summary>Gets the originating node identity.</summary>
    public Guid HostId { get; init; }

    /// <summary>Gets the originating machine.</summary>
    public string Machine { get; init; } = string.Empty;

    /// <summary>Gets the original absolute folder.</summary>
    public string Root { get; init; } = string.Empty;

    /// <summary>Gets the supported regular files before the turn.</summary>
    public Dictionary<string, byte[]> Before { get; init; } = [];

    /// <summary>Gets the changed regular files after the turn.</summary>
    public Dictionary<string, byte[]> After { get; init; } = [];
}
