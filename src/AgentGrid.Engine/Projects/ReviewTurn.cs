// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>A completed local turn available for file review, without conversation content.</summary>
internal sealed record ReviewTurn
{
    /// <summary>Gets the display description.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>Gets the changed relative paths.</summary>
    public string[] Paths { get; init; } = [];

    /// <summary>Gets the retained checkpoint identity.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the originating task or group identity.</summary>
    public Guid TaskId { get; init; }
}
