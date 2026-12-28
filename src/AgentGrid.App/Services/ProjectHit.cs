// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A non-overlapping literal match set in a single reviewed version.</summary>
/// <param name="Path">The normalized path.</param>
/// <param name="Original">The reviewed disk snapshot.</param>
/// <param name="Query">The requested text.</param>
/// <param name="Comparison">The comparison mode.</param>
/// <param name="Count">The number of matches in this file.</param>
/// <param name="Preview">The first matching line excerpt.</param>
internal sealed record ProjectHit(string Path, WorkspaceDocument Original, string Query, StringComparison Comparison, int Count, string Preview)
{
    /// <summary>Locates the first occurrence and counts all replacements without materializing a new buffer.</summary>
    /// <param name="path">The relative path.</param>
    /// <param name="document">The original contents.</param>
    /// <param name="query">The nonempty literal.</param>
    /// <param name="comparison">The matching mode.</param>
    /// <returns>The file match information or null.</returns>
    internal static ProjectHit? Find(string path, WorkspaceDocument document, string query, StringComparison comparison)
    {
        const int before = 42;
        const int length = 150;
        ArgumentException.ThrowIfNullOrEmpty(query);
        var text = document.Text;
        var first = text.IndexOf(query, comparison);
        if (first < 0)
        {
            return null;
        }

        var count = 0;
        for (var index = first; index >= 0; index = text.IndexOf(query, index + query.Length, comparison))
        {
            count++;
        }

        var line = text.AsSpan(0, first).Count('\n') + 1;
        var start = Math.Max(first - before, text.LastIndexOf('\n', first) + 1);
        var sample = text.Substring(start, Math.Min(text.Length - start, length));
        var excerpt = sample.AsSpan().IndexOfAny('\r', '\n');
        return new(path, document, query, comparison, count, $"Line {line}  ·  {(excerpt < 0 ? sample : sample[..excerpt])}");
    }

    /// <summary>Builds a bounded replacement from the reviewed snapshot.</summary>
    /// <param name="replacement">The literal replacement.</param>
    /// <returns>The edited contents.</returns>
    /// <exception cref="IOException">The output would exceed the editor limit.</exception>
    internal string Replace(string replacement)
    {
        const int maximum = 1024 * 1024;
        if (Original.Text.Length + ((long)Count * (replacement.Length - Query.Length)) > maximum)
        {
            throw new IOException("The proposed replacement would exceed the editor limit.");
        }

        return Original.Text.Replace(Query, replacement, Comparison);
    }
}
