// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace AgentGrid.Engine.Projects;

/// <summary>Walks observed file transitions backwards from the bytes under review.</summary>
internal static class OriginReview
{
    /// <summary>Reads the current revision.</summary>
    private const string Revision = "rev-parse";

    /// <summary>Identifies a gap in the observed changes.</summary>
    private const string Unknown = "Unknown";

    /// <summary>Classifies the changed files without guessing from timestamps or Git author identity.</summary>
    /// <param name="root">Local checkout.</param>
    /// <param name="paths">Changed paths in the project.</param>
    /// <param name="token">Cancels hashing and repository reads.</param>
    /// <returns>Contributors and gaps for each file.</returns>
    /// <exception cref="IOException">The branch moved during review.</exception>
    internal static async Task<OriginRow[]> ReadAsync(string root, string[] paths, CancellationToken token)
    {
        var history = await OriginStore.ReadAsync(root, token).ConfigureAwait(false);
        Dictionary<string, List<OriginEvent>> byPath = [];
        foreach (var item in history)
        {
            ref var entries = ref CollectionsMarshal.GetValueRefOrAddDefault(byPath, item.Path, out _);
            (entries ??= []).Add(item);
        }

        var head = await Git.ReadAsync(root, [Revision, "HEAD"], token).ConfigureAwait(false);
        List<OriginRow> rows = [];
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (!byPath.TryGetValue(path, out var events))
            {
                rows.Add(new(path, Unknown, "No observation", string.Empty, "No retained worker merge or editor save for this path."));
                continue;
            }

            await InspectAsync(root, path, head, [.. events], rows, token).ConfigureAwait(false);
        }

        if (head != await Git.ReadAsync(root, [Revision, "HEAD"], token).ConfigureAwait(false))
        {
            throw new IOException("HEAD changed during attribution. Refresh the review.");
        }

        return [.. rows];
    }

    /// <summary>Resolves both endpoints without following links or invoking clean filters.</summary>
    /// <param name="root">Checkout folder.</param>
    /// <param name="path">Relative file.</param>
    /// <param name="head">Pinned revision.</param>
    /// <param name="events">Oldest to newest observations.</param>
    /// <param name="rows">Evidence collected so far.</param>
    /// <param name="token">Cancels the inspection.</param>
    /// <returns>The pending inspection.</returns>
    private static async Task InspectAsync(string root, string path, string head, OriginEvent[] events, List<OriginRow> rows, CancellationToken token)
    {
        try
        {
            var local = ReviewComparisons.SafePath(root, path);
            var entry = await Git.ReadAsync(root, ["--literal-pathspecs", "ls-tree", "-z", head, "--", path], token).ConfigureAwait(false);
            var start = entry.Length == 0 ? string.Empty : entry[..entry.IndexOf('\t')].Split(' ')[2];
            var current = File.Exists(local)
                ? await Git.ReadAsync(root, ["hash-object", "--no-filters", "--", path], token).ConfigureAwait(false)
                : string.Empty;
            Trace(rows, events, head, start, current);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            rows.Add(new(path, Unknown, "Cannot verify", string.Empty, error.Message));
        }
    }

    /// <summary>Follows only a contiguous suffix ending in the observed working file.</summary>
    /// <param name="rows">Evidence to display.</param>
    /// <param name="events">Transitions for one path.</param>
    /// <param name="head">Current revision.</param>
    /// <param name="start">Committed file.</param>
    /// <param name="current">Working file.</param>
    private static void Trace(List<OriginRow> rows, OriginEvent[] events, string head, string start, string current)
    {
        var path = events[^1].Path;
        if (start == current)
        {
            rows.Add(new(path, Unknown, "No net change", string.Empty, "Working content matches HEAD. Staged or metadata changes have no verified origin."));
            return;
        }

        for (var index = events.Length - 1; index >= 0; index--)
        {
            var item = events[index];
            if (current != item.After)
            {
                rows.Add(new(path, Unknown, "Unobserved edit", string.Empty, $"Expected {Short(item.After)}, found {Short(current)}. External writes or Git filters can break the chain."));
                return;
            }

            var moved = item.Head != head;
            rows.Add(Describe(item, moved));
            if (moved || item.Before == start)
            {
                return;
            }

            current = item.Before;
        }

        rows.Add(new(path, Unknown, "Earlier changes", string.Empty, $"HEAD {Short(start)} differs from the first recorded input {Short(current)}."));
    }

    /// <summary>Explains a single observed operation, including ambiguous merges.</summary>
    /// <param name="item">Recorded transition.</param>
    /// <param name="moved">Whether history changed.</param>
    /// <returns>The review row.</returns>
    private static OriginRow Describe(OriginEvent item, bool moved)
    {
        var human = item.TaskId == Guid.Empty;
        var kind = human ? "Human" : "Worker";
        var actor = human ? "Master editor save" : item.Worker;
        var reason = human ? "Saved in the editor" : $"Merged run {item.RunId:D}";
        if (item.Conflict || moved)
        {
            kind = "Ambiguous";
            reason = moved ? "HEAD changed since capture. A rebase or checkout can invalidate attribution." : "Overlapping edits or a merge conflict. Authorship may be shared.";
        }

        var proof = $"{reason} · {item.When:u}\n{Short(item.Before)} → {Short(item.After)} · HEAD {Short(item.Head)}";
        return new(item.Path, kind, actor, human ? string.Empty : item.TaskId.ToString("D"), proof);
    }

    /// <summary>Formats a blob identifier for comparison.</summary>
    /// <param name="value">Git object ID or absence.</param>
    /// <returns>Readable identifier.</returns>
    private static string Short(string value)
    {
        const int width = 12;
        return value.Length == 0 ? "absent" : value[..Math.Min(width, value.Length)];
    }
}
