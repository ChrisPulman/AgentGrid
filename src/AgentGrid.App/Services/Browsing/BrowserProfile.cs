// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Browsing;

/// <summary>A dedicated AgentGrid browser identity.</summary>
/// <param name="Id">The owned directory identity.</param>
/// <param name="Name">The owner-visible name.</param>
internal sealed record BrowserProfile(Guid Id, string Name)
{
    /// <summary>Gets the clean bookmark addresses.</summary>
    public string[] Bookmarks { get; init; } = [];

    /// <summary>Gets the viewport width.</summary>
    public int Width { get; init; } = 1280;

    /// <summary>Gets the viewport height.</summary>
    public int Height { get; init; } = 800;
}
