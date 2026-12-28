// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>A comparison pinned to resolved commits and a tracked worktree state.</summary>
internal sealed record ReviewComparison
{
    /// <summary>Gets the human readable revision names.</summary>
    public required string Label { get; init; }

    /// <summary>Gets the complete bounded text patch.</summary>
    public required string Patch { get; init; }

    /// <summary>Gets literal repository relative changed paths.</summary>
    public required string[] Paths { get; init; }

    /// <summary>Gets the repository identity.</summary>
    internal required string Root { get; init; }

    /// <summary>Gets the resolved base commit.</summary>
    internal required string Base { get; init; }

    /// <summary>Gets the resolved head commit.</summary>
    internal required string Head { get; init; }

    /// <summary>Gets whether the target is the tracked worktree.</summary>
    internal bool Working { get; init; }

    /// <summary>Gets raw byte identities for changed local files.</summary>
    internal Dictionary<string, string> FileStates { get; init; } = [];

    /// <summary>Gets the full binary patch used to detect local drift.</summary>
    internal string State { get; init; } = string.Empty;
}
