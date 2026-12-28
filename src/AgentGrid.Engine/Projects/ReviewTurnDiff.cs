// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>The bounded text comparison of two retained file versions.</summary>
internal sealed record ReviewTurnDiff
{
    /// <summary>Gets the unified patch or a binary diagnostic.</summary>
    public string Patch { get; init; } = string.Empty;

    /// <summary>Gets the original text bytes, or null for absent or binary files.</summary>
    public byte[]? Before { get; init; }

    /// <summary>Gets the completed text bytes, or null for absent or binary files.</summary>
    public byte[]? After { get; init; }
}
