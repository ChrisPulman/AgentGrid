// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;

namespace AgentGrid.App.ViewModels;

/// <summary>A visible row in the expandable project tree.</summary>
/// <param name="Path">Project-relative path without a trailing separator.</param>
/// <param name="Directory">Whether the row can be expanded.</param>
/// <param name="Depth">The nesting level.</param>
/// <param name="Expanded">Whether children are visible.</param>
internal sealed record ExplorerEntry(string Path, bool Directory, int Depth, bool Expanded = false)
{
    /// <summary>Horizontal spacing per level.</summary>
    private const int Indent = 14;

    /// <summary>Gets the file or folder name.</summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Gets the expansion indicator.</summary>
    public string Marker => (Directory, Expanded) switch
    {
        (true, true) => "▾",
        (true, false) => "▸",
        _ => "·",
    };

    /// <summary>Gets the indentation of this row.</summary>
    public Thickness Inset => new(Depth * Indent, 0, 0, 0);
}
