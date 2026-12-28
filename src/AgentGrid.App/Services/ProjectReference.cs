// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Services;

/// <summary>A reviewed excerpt tied to a particular host, project folder and file revision.</summary>
/// <param name="Place">The source folder.</param>
/// <param name="Path">The project-relative file name.</param>
/// <param name="Label">The file name and inclusive range.</param>
/// <param name="Preview">The exact prompt block, including its source label.</param>
/// <param name="Revision">The digest of the complete source file.</param>
internal sealed record ProjectReference(PlaceViewModel Place, string Path, string Label, string Preview, byte[] Revision)
{
    /// <summary>Gets the saved group authorizing a cross-root reference.</summary>
    internal Guid GroupId { get; init; }

    /// <summary>Gets the exact project whose root supplied the excerpt.</summary>
    internal Guid SourceProjectId { get; init; }

    /// <summary>Gets the project whose draft accepted this reference.</summary>
    internal Guid TargetProjectId { get; init; }

    /// <summary>Gets the destination folder at attachment time.</summary>
    internal PlaceViewModel? TargetPlace { get; init; }

    /// <summary>Captures a numbered range as text so queue processing never resolves a moving path.</summary>
    /// <param name="place">The source folder.</param>
    /// <param name="path">The relative path.</param>
    /// <param name="text">The decoded file.</param>
    /// <param name="first">First line, starting at one.</param>
    /// <param name="last">Last line, inclusive.</param>
    /// <returns>The selection.</returns>
    internal static ProjectReference Create(PlaceViewModel place, string path, string text, int first, int last)
    {
        var lines = text.Split('\n');
        ArgumentOutOfRangeException.ThrowIfLessThan(first, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(last, first);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(last, lines.Length);
        var label = $"{path}#L{first}-L{last}";
        var excerpt = string.Join("\n", lines, first - 1, last - first + 1);
        if (last < lines.Length && excerpt.EndsWith('\r'))
        {
            excerpt = excerpt[..^1];
        }

        return new(place, path, label, $"[Source: {label}]\n{excerpt}\n[End of source]", Digest(text));
    }

    /// <summary>Checks the complete file, including lines outside the selected range.</summary>
    /// <param name="text">The current contents on the source host.</param>
    /// <returns>Whether the source still matches.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsCurrent(string text) => CryptographicOperations.FixedTimeEquals(Revision, Digest(text));

    /// <summary>Identifies a file without retaining unselected lines.</summary>
    /// <param name="text">All the file text.</param>
    /// <returns>The revision.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] Digest(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}
