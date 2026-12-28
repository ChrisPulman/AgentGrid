// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;

namespace AgentGrid.App.Services;

/// <summary>Defines the bounded versioned contents of the private worktree registry.</summary>
internal sealed record WorktreeData
{
    /// <summary>Gets the supported private registry format version.</summary>
    [JsonRequired]
    public int Version { get; init; } = 1;

    /// <summary>Gets the default preparation settings.</summary>
    [JsonRequired]
    public WorktreeOptions Defaults { get; init; } = new();

    /// <summary>Gets the exact project-specific option overrides.</summary>
    [JsonRequired]
    public WorktreeProjectOptions[] Projects { get; init; } = [];

    /// <summary>Gets the retained checkout identities.</summary>
    [JsonRequired]
    public WorktreeEntry[] Entries { get; init; } = [];
}
