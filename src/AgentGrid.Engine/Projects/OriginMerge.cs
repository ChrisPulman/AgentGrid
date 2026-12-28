// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Engine.Projects;

/// <summary>Records the actual blob transitions applied when a worker result is merged.</summary>
internal static class OriginMerge
{
    /// <summary>The maximum number of paths retained in one operation.</summary>
    private const int MaximumPaths = 4096;

    /// <summary>The maximum raw transition output.</summary>
    private const int MaximumDiff = 4 * 1024 * 1024;

    /// <summary>The number of NUL-delimited fields in each raw change.</summary>
    private const int ChangeFields = 2;

    /// <summary>The location of the original blob identity in the raw header.</summary>
    private const int BeforeIndex = 2;

    /// <summary>Captures merge evidence and reports capture failures after the merge succeeds.</summary>
    /// <param name="root">The exact checkout receiving the changes.</param>
    /// <param name="start">The common worker starting snapshot.</param>
    /// <param name="before">The checkout snapshot immediately before applying the merge.</param>
    /// <param name="after">The merged tree applied to the checkout.</param>
    /// <param name="conflicts">Paths with merge conflict markers.</param>
    /// <param name="actor">The returning worker identity.</param>
    /// <param name="token">Stops evidence capture.</param>
    /// <returns>An empty string or a capture warning that must be shown in the merge result.</returns>
    internal static async Task<string> RecordAsync(string root, string start, string before, string after, string[] conflicts, OriginActor? actor, CancellationToken token)
    {
        if (actor is null || actor.TaskId == Guid.Empty || actor.RunId == Guid.Empty)
        {
            return string.Empty;
        }

        try
        {
            if (!await OriginStore.EnabledAsync(root, token).ConfigureAwait(false))
            {
                return string.Empty;
            }

            var changes = await ReadChangesAsync(root, before, after, token).ConfigureAwait(false);
            var intervening = await ReadChangesAsync(root, start, before, token).ConfigureAwait(false);
            var head = await Git.ReadAsync(root, ["rev-parse", "--verify", $"{before}^"], token).ConfigureAwait(false);
            await OriginStore.AppendAsync(root, CreateEvents(changes, intervening, conflicts, head, actor), token).ConfigureAwait(false);
            return string.Empty;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or OperationCanceledException or InvalidDataException)
        {
            return " Attribution capture incomplete. Refresh attribution to inspect unknown changes.";
        }
    }

    /// <summary>Marks any concurrently edited file or explicit merge conflict ambiguous.</summary>
    /// <param name="changes">The file transitions actually applied.</param>
    /// <param name="intervening">Edits made to the receiving checkout since the worker started.</param>
    /// <param name="conflicts">Explicit Git merge conflicts.</param>
    /// <param name="head">The checkout revision recorded by the pre-merge snapshot.</param>
    /// <param name="actor">The actual worker identity.</param>
    /// <returns>The local evidence records.</returns>
    private static OriginEvent[] CreateEvents(Transition[] changes, Transition[] intervening, string[] conflicts, string head, OriginActor actor)
    {
        var overlaps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in intervening)
        {
            _ = overlaps.Add(change.Path);
        }

        overlaps.UnionWith(conflicts);
        var when = TimeProvider.System.GetUtcNow();
        List<OriginEvent> events = [];
        foreach (var change in changes)
        {
            events.Add(new(change.Path, change.Before, change.After, head, actor.TaskId, actor.RunId, actor.Worker, overlaps.Contains(change.Path), when));
        }

        return [.. events];
    }

    /// <summary>Reads literal path and full blob identities from Git's NUL-delimited raw diff.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="before">The original tree or commit.</param>
    /// <param name="after">The resulting tree or commit.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The exact changed blob transitions.</returns>
    /// <exception cref="InvalidOperationException">The transition output is incomplete or too large.</exception>
    private static async Task<Transition[]> ReadChangesAsync(string root, string before, string after, CancellationToken token)
    {
        var raw = await Git.ReadAsync(root, ["diff-tree", "-r", "--raw", "--no-abbrev", "--no-renames", "--no-commit-id", "-z", before, after], token).ConfigureAwait(false);
        if (raw.Length > MaximumDiff)
        {
            throw new InvalidOperationException("The attribution transition exceeds the capture limit.");
        }

        var fields = raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length % ChangeFields != 0 || fields.Length / ChangeFields > MaximumPaths)
        {
            throw new InvalidOperationException("The attribution transition is incomplete or has too many paths.");
        }

        List<Transition> changes = [];
        for (var index = 0; index < fields.Length; index += ChangeFields)
        {
            var header = fields[index].Split(' ');
            if (header.Length != 5 || !header[0].StartsWith(':'))
            {
                throw new InvalidOperationException("The attribution transition has invalid metadata.");
            }

            changes.Add(new(fields[index + 1], Nonzero(header[BeforeIndex]), Nonzero(header[3])));
        }

        return [.. changes];
    }

    /// <summary>Converts Git's absent object marker into the explicit absence value.</summary>
    /// <param name="value">The full object identity.</param>
    /// <returns>The object identity or an empty absence marker.</returns>
    private static string Nonzero(string value)
    {
        foreach (var character in value)
        {
            if (character != '0')
            {
                return value;
            }
        }

        return string.Empty;
    }

    /// <summary>A path's exact before and after blob identity.</summary>
    /// <param name="Path">The literal relative path.</param>
    /// <param name="Before">The earlier blob or absence.</param>
    /// <param name="After">The later blob or absence.</param>
    private sealed record Transition(string Path, string Before, string After);
}
