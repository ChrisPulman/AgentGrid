// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Scans supported project text files for literal matches without executing repository tools.</summary>
internal static class ProjectSearch
{
    /// <summary>Limits filesystem traversal per explicit search.</summary>
    private const int EntryLimit = 10_000;

    /// <summary>Bounds decoded input per search.</summary>
    private const int CharacterLimit = 32 * 1024 * 1024;

    /// <summary>Maximum number of files kept for review.</summary>
    private const int MatchLimit = 500;

    /// <summary>Searches the project tree and retains exact matched snapshots for conflict detection.</summary>
    /// <param name="root">The local project root.</param>
    /// <param name="query">The literal text.</param>
    /// <param name="comparison">The case sensitivity.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <returns>The matches and any incomplete scan details.</returns>
    internal static async Task<(ProjectHit[] Hits, int Skipped, bool Limited)> FindAsync(string root, string query, StringComparison comparison, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrEmpty(query);
        var matches = new List<ProjectHit>();
        var folders = new Queue<string>();
        folders.Enqueue(string.Empty);
        var examined = 0;
        var characters = 0;
        var skipped = 0;
        while (folders.TryDequeue(out var folder))
        {
            var entries = await WorkspaceFiles.ListAsync(root, folder, token).ConfigureAwait(false);
            foreach (var path in entries)
            {
                token.ThrowIfCancellationRequested();
                examined++;
                if (examined > EntryLimit || characters >= CharacterLimit || matches.Count >= MatchLimit)
                {
                    return ([.. matches], skipped, true);
                }

                if (path.EndsWith('/'))
                {
                    folders.Enqueue(path[..^1]);
                    continue;
                }

                var (document, missing) = await ReadTextAsync(root, path, token).ConfigureAwait(false);
                skipped += missing;
                characters += document?.Text.Length ?? 0;
                Collect(matches, path, document, query, comparison);
            }
        }

        return ([.. matches], skipped, false);
    }

    /// <summary>Reads searchable text while excluding binary previews.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="path">The relative path.</param>
    /// <param name="token">The search cancellation.</param>
    /// <returns>The snapshot when readable.</returns>
    private static async Task<(WorkspaceDocument? Document, int Missing)> ReadTextAsync(string root, string path, CancellationToken token)
    {
        try
        {
            return WorkspaceFiles.IsBinaryPreview(path) ? (null, 0) : (await ReadSnapshotAsync(root, path, token).ConfigureAwait(false), 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (null, 1);
        }
    }

    /// <summary>Allows a briefly locked file to finish closing before classifying the search as incomplete.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="path">The relative file.</param>
    /// <param name="token">Stops waiting and reading.</param>
    /// <returns>A fully revalidated snapshot.</returns>
    private static async Task<WorkspaceDocument> ReadSnapshotAsync(string root, string path, CancellationToken token)
    {
        const int sharingViolation = unchecked((int)0x80070020);
        const int linuxWouldBlock = 11;
        const int macWouldBlock = 35;
        const int retries = 4;
        const int delay = 50;
        var wouldBlock = OperatingSystem.IsMacOS() ? macWouldBlock : linuxWouldBlock;
        var lockError = OperatingSystem.IsWindows() ? sharingViolation : wouldBlock;
        var attempt = 0;
        while (true)
        {
            try
            {
                return await WorkspaceFiles.OpenAsync(root, path, token).ConfigureAwait(false);
            }
            catch (IOException error) when (error.HResult == lockError && attempt < retries)
            {
                attempt++;
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Collects only files with a match.</summary>
    /// <param name="matches">The results.</param>
    /// <param name="path">The file path.</param>
    /// <param name="document">The file contents.</param>
    /// <param name="query">The requested text.</param>
    /// <param name="comparison">The comparison mode.</param>
    private static void Collect(List<ProjectHit> matches, string path, WorkspaceDocument? document, string query, StringComparison comparison)
    {
        if (document is not null && ProjectHit.Find(path, document, query, comparison) is { } hit)
        {
            matches.Add(hit);
        }
    }
}
