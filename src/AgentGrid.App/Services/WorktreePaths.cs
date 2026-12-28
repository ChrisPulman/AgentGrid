// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Provisions explicit copied or shared project paths without overwriting a new worktree.</summary>
internal static class WorktreePaths
{
    /// <summary>The maximum explicit path selections.</summary>
    private const int MaximumSelections = 64;

    /// <summary>The maximum configuration text length.</summary>
    private const int MaximumSettingsCharacters = 64 * 1024;

    /// <summary>The maximum portable relative path length.</summary>
    private const int MaximumPathCharacters = 1024;

    /// <summary>The maximum source entries inspected before provisioning.</summary>
    private const int MaximumEntries = 4096;

    /// <summary>The maximum directory depth beneath an explicit selected folder.</summary>
    private const int MaximumDepth = 16;

    /// <summary>The bounded asynchronous file-copy buffer.</summary>
    private const int BufferBytes = 64 * 1024;

    /// <summary>The path comparison used by ordinary Windows and macOS worktrees.</summary>
    private static readonly StringComparison _comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>Known private files or reserved directories that must not be provisioned.</summary>
    private static readonly HashSet<string> _privateNames =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".git", ".hg", ".svn", ".ssh", ".aws", ".azure", ".kube", ".gnupg", ".credentials", ".secrets",
        ".netrc", ".npmrc", ".pypirc", ".git-credentials", ".gitconfig", "credentials", "secrets", "credentials.json",
        "secrets.json", "local.settings.json", "id_rsa", "id_ed25519", "id_ecdsa", "id_dsa", "authorized_keys",
    ];

    /// <summary>Potential private credential containers that are not copied or shared.</summary>
    private static readonly HashSet<string> _privateExtensions = [with(StringComparer.OrdinalIgnoreCase), ".key", ".pem", ".pfx", ".p12", ".p8", ".jks", ".keystore"];

    /// <summary>Validates every selection before copying files or creating explicit symbolic links.</summary>
    /// <param name="root">The original local project root.</param>
    /// <param name="target">The existing new worktree root.</param>
    /// <param name="copies">Newline-separated relative paths to copy.</param>
    /// <param name="shares">Newline-separated relative paths to link to the original project.</param>
    /// <param name="token">Stops validation and copying.</param>
    /// <returns>The provisioning operation.</returns>
    /// <exception cref="IOException">A path is unsafe, overlapping, oversized, already present or cannot be linked.</exception>
    internal static async Task ApplyAsync(string root, string target, string copies, string shares, CancellationToken token)
    {
        var created = new List<CreatedPath>();
        string? destination = null;
        try
        {
            token.ThrowIfCancellationRequested();
            var source = CheckRoot(root);
            destination = CheckRoot(target);
            if (Within(source, destination))
            {
                throw new IOException("Choose a new worktree distinct from the original project and its ancestors.");
            }

            var selections = ReadSelections(copies, shares);
            var plan = Plan(source, destination, selections, token);
            await ExecuteAsync(destination, plan, created, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OperationCanceledException)
        {
            var cleanup = destination is null ? null : RollBack(destination, created);
            if (cleanup is not null)
            {
                throw new IOException(
                    "Worktree path setup stopped. Some newly created paths could not be removed safely. The original project was not changed.",
                    new AggregateException(exception, cleanup));
            }

            if (exception is OperationCanceledException)
            {
                throw;
            }

            throw new IOException($"Worktree path setup stopped without overwriting existing files. {exception.Message}", exception);
        }
    }

    /// <summary>Executes only the fully validated provisioning plan.</summary>
    /// <param name="root">The target root.</param>
    /// <param name="plan">The reviewed ordered operations.</param>
    /// <param name="created">Owned paths for rollback.</param>
    /// <param name="token">Stops provisioning.</param>
    /// <returns>The provisioning operation.</returns>
    private static async Task ExecuteAsync(string root, List<Entry> plan, List<CreatedPath> created, CancellationToken token)
    {
        foreach (var entry in plan)
        {
            token.ThrowIfCancellationRequested();
            EnsureParents(root, entry.Destination, created);
            if (entry.Shared)
            {
                CreateShare(root, entry, created);
            }
            else if (entry.Directory)
            {
                CreateDirectory(root, entry.Destination, created);
            }
            else
            {
                await CopyAsync(root, entry, created, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Rejects ambiguous filesystem component syntax.</summary>
    /// <param name="part">One path component.</param>
    /// <returns>Whether the component is ambiguous.</returns>
    private static bool InvalidComponent(string part) =>
        part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Contains('\\', StringComparison.Ordinal);

    /// <summary>Reads two explicit path lists and rejects duplicate or nested destinations across them.</summary>
    /// <param name="copies">The copy selections.</param>
    /// <param name="shares">The share selections.</param>
    /// <returns>The bounded relative selections.</returns>
    /// <exception cref="IOException">A selection is invalid, repeated or overlaps another selection.</exception>
    private static List<Selection> ReadSelections(string copies, string shares)
    {
        var selections = new List<Selection>();
        AddSelections(copies, false, selections);
        AddSelections(shares, true, selections);
        for (var index = 0; index < selections.Count; index++)
        {
            for (var previous = 0; previous < index; previous++)
            {
                if (RelativeWithin(selections[previous].Relative, selections[index].Relative) || RelativeWithin(selections[index].Relative, selections[previous].Relative))
                {
                    throw new IOException("Copy and shared paths must be distinct and cannot contain one another.");
                }
            }
        }

        return selections;
    }

    /// <summary>Parses one bounded newline-separated selection list.</summary>
    /// <param name="text">The explicit list.</param>
    /// <param name="shared">Whether each item should become an explicit link.</param>
    /// <param name="selections">The combined list.</param>
    /// <exception cref="IOException">The list is too large or contains an unsafe path.</exception>
    private static void AddSelections(string text, bool shared, List<Selection> selections)
    {
        if (text is null || text.Length > MaximumSettingsCharacters)
        {
            throw new IOException("Keep each worktree path list within 64 Ki characters.");
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (selections.Count == MaximumSelections)
            {
                throw new IOException("Select at most 64 copied and shared paths together.");
            }

            selections.Add(new(NormalizeRelative(line), shared));
        }
    }

    /// <summary>Validates complete source trees and all absent destination roots before the first write.</summary>
    /// <param name="source">The validated project root.</param>
    /// <param name="target">The validated worktree root.</param>
    /// <param name="selections">The disjoint selected paths.</param>
    /// <param name="token">Stops validation.</param>
    /// <returns>The ordered copy and link operations.</returns>
    /// <exception cref="IOException">A source overlaps the worktree or a destination already exists.</exception>
    private static List<Entry> Plan(string source, string target, List<Selection> selections, CancellationToken token)
    {
        var plan = new List<Entry>();
        var budget = new Budget();
        foreach (var selection in selections)
        {
            token.ThrowIfCancellationRequested();
            var from = Path.Combine(source, selection.Relative.Replace('/', Path.DirectorySeparatorChar));
            var to = Path.Combine(target, selection.Relative.Replace('/', Path.DirectorySeparatorChar));
            var attributes = CheckSource(from);
            var directory = (attributes & FileAttributes.Directory) != 0;
            if (Within(from, target) || (directory && Within(target, from)))
            {
                throw new IOException("A copied or shared source cannot contain the worktree or lie inside it.");
            }

            CheckDestinationParents(target, to);
            RequireAbsent(to);
            InspectTree(from, to, selection.Shared, plan, budget, token);
            if (selection.Shared)
            {
                plan.Add(new(from, to, directory, true, 0));
            }
        }

        return plan;
    }

    /// <summary>Inspects every source descendant, including shared folders, without following links.</summary>
    /// <param name="source">The selected source entry.</param>
    /// <param name="destination">Its absent destination.</param>
    /// <param name="shared">Whether only the top-level link will be created.</param>
    /// <param name="plan">The ordered copy operations.</param>
    /// <param name="budget">The shared entry and byte budget.</param>
    /// <param name="token">Stops enumeration.</param>
    private static void InspectTree(string source, string destination, bool shared, List<Entry> plan, Budget budget, CancellationToken token)
    {
        var pending = new Queue<(string Source, string Destination, int Depth)>();
        pending.Enqueue((source, destination, 0));
        while (pending.TryDequeue(out var item))
        {
            token.ThrowIfCancellationRequested();
            var attributes = CheckSource(item.Source);
            var folder = (attributes & FileAttributes.Directory) != 0;
            budget.Visit();
            if (!folder)
            {
                var length = new FileInfo(item.Source).Length;
                if (!shared)
                {
                    budget.Copy(length);
                    plan.Add(new(item.Source, item.Destination, false, false, length));
                }

                continue;
            }

            if (!shared)
            {
                plan.Add(new(item.Source, item.Destination, true, false, 0));
            }

            QueueChildren(item, pending, token);
        }
    }

    /// <summary>Adds validated immediate children while enforcing the depth bound.</summary>
    /// <param name="item">The current source and destination folder.</param>
    /// <param name="pending">The bounded traversal queue.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <exception cref="IOException">A path is unsafe or exceeds the depth or entry limit.</exception>
    private static void QueueChildren((string Source, string Destination, int Depth) item, Queue<(string Source, string Destination, int Depth)> pending, CancellationToken token)
    {
        foreach (var child in Directory.EnumerateFileSystemEntries(item.Source))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(child);
            CheckComponent(name);
            if (item.Depth == MaximumDepth || pending.Count == MaximumEntries)
            {
                throw new IOException("The selected worktree paths exceed the bounded depth or entry count.");
            }

            pending.Enqueue((child, Path.Combine(item.Destination, name), item.Depth + 1));
        }
    }

    /// <summary>Copies exactly the reviewed bounded file length into a new destination file.</summary>
    /// <param name="root">The target worktree root.</param>
    /// <param name="entry">The validated copy.</param>
    /// <param name="created">The journal of paths created by this operation.</param>
    /// <param name="token">Stops copying.</param>
    /// <returns>The copy operation.</returns>
    /// <exception cref="IOException">The source changed or the destination is no longer absent.</exception>
    private static async Task CopyAsync(string root, Entry entry, List<CreatedPath> created, CancellationToken token)
    {
        _ = CheckSource(entry.Source);
        CheckDestinationParents(root, entry.Destination);
        RequireAbsent(entry.Destination);
        await using var input = new FileStream(entry.Source, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous });
        if (input.Length != entry.Length)
        {
            throw new IOException("A selected source changed after validation. Retry worktree path setup.");
        }

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = File.GetUnixFileMode(entry.Source);
        }

        await using var output = new FileStream(entry.Destination, options);
        created.Add(new(entry.Destination, false, null));
        await CopyLengthAsync(input, output, entry.Length, token).ConfigureAwait(false);
        if (input.Length != entry.Length)
        {
            throw new IOException("A selected source changed while being copied. Retry worktree path setup.");
        }

        await output.FlushAsync(token).ConfigureAwait(false);
    }

    /// <summary>Keeps a growing input from exceeding the validated aggregate copy budget.</summary>
    /// <param name="input">The opened source.</param>
    /// <param name="output">The newly created destination.</param>
    /// <param name="length">The exact validated byte count.</param>
    /// <param name="token">Stops reads and writes.</param>
    /// <returns>The bounded transfer.</returns>
    /// <exception cref="IOException">The source was shortened during the copy.</exception>
    private static async Task CopyLengthAsync(Stream input, Stream output, long length, CancellationToken token)
    {
        var buffer = new byte[BufferBytes];
        var remaining = length;
        while (remaining > 0)
        {
            var wanted = (int)Math.Min(buffer.Length, remaining);
            var read = await input.ReadAsync(buffer.AsMemory(0, wanted), token).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("A selected source was shortened while being copied.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            remaining -= read;
        }
    }

    /// <summary>Creates only an explicitly selected file or directory link without a copy fallback.</summary>
    /// <param name="root">The worktree root.</param>
    /// <param name="entry">The selected shared path.</param>
    /// <param name="created">The new-path journal.</param>
    /// <exception cref="IOException">The platform denies symbolic links or the selected source changed type.</exception>
    private static void CreateShare(string root, in Entry entry, List<CreatedPath> created)
    {
        var attributes = CheckSource(entry.Source);
        if (entry.Directory != ((attributes & FileAttributes.Directory) != 0))
        {
            throw new IOException("The selected shared source changed type after validation.");
        }

        CheckDestinationParents(root, entry.Destination);
        RequireAbsent(entry.Destination);
        try
        {
            if (entry.Directory)
            {
                _ = Directory.CreateSymbolicLink(entry.Destination, entry.Source);
            }
            else
            {
                _ = File.CreateSymbolicLink(entry.Destination, entry.Source);
            }

            created.Add(new(entry.Destination, entry.Directory, entry.Source));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or NotSupportedException)
        {
            throw new IOException("Shared paths require symbolic-link permission on this platform. No shared-path copy fallback was made. Check that the destination is still absent.", exception);
        }
    }

    /// <summary>Creates missing ordinary parents without claiming an already existing directory as owned cleanup state.</summary>
    /// <param name="root">The target worktree root.</param>
    /// <param name="destination">The planned new path.</param>
    /// <param name="created">The new-path journal.</param>
    private static void EnsureParents(string root, string destination, List<CreatedPath> created)
    {
        var parent = Path.GetDirectoryName(destination)!;
        var relative = Path.GetRelativePath(root, parent);
        if (relative == ".")
        {
            return;
        }

        var current = root;
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, part);
            if (ExistingAttributes(current) is { } attributes)
            {
                RequireDirectory(attributes);
                CheckAncestors(current);
            }
            else
            {
                CreateDirectory(root, current, created);
            }
        }
    }

    /// <summary>Uses a unique empty sibling and a no-overwrite move to prove directory cleanup ownership.</summary>
    /// <param name="root">The target root.</param>
    /// <param name="path">The new ordinary directory.</param>
    /// <param name="created">The owned-path journal.</param>
    private static void CreateDirectory(string root, string path, List<CreatedPath> created)
    {
        CheckDestinationParents(root, path);
        RequireAbsent(path);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".agentgrid-path-{Guid.NewGuid():N}");
        try
        {
            RequireAbsent(temporary);
            _ = Directory.CreateDirectory(temporary);
            CheckAncestors(temporary);
            Directory.Move(temporary, path);
            created.Add(new(path, true, null));
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary, recursive: false);
            }
        }
    }

    /// <summary>Removes only journaled new paths, in reverse order, without recursive deletion.</summary>
    /// <param name="root">The worktree root.</param>
    /// <param name="created">The owned new paths.</param>
    /// <returns>A cleanup failure that requires inspection, or null after complete cleanup.</returns>
    private static AggregateException? RollBack(string root, List<CreatedPath> created)
    {
        var errors = new List<Exception>();
        for (var index = created.Count - 1; index >= 0; index--)
        {
            var path = created[index];
            try
            {
                CheckDestinationParents(root, path.Path);
                if (path.SharedSource is not null)
                {
                    CheckOwnedLink(path);
                }
                else
                {
                    CheckAncestors(path.Path);
                }

                if (path.Directory)
                {
                    Directory.Delete(path.Path, recursive: false);
                }
                else
                {
                    File.Delete(path.Path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Add(exception);
            }
        }

        return errors.Count == 0 ? null : new AggregateException(errors);
    }

    /// <summary>Checks that rollback is unlinking the exact explicitly created link.</summary>
    /// <param name="path">The journaled link.</param>
    /// <exception cref="IOException">Another process replaced the link or changed its target.</exception>
    private static void CheckOwnedLink(CreatedPath path)
    {
        FileSystemInfo info = path.Directory ? new DirectoryInfo(path.Path) : new FileInfo(path.Path);
        if (info.LinkTarget is not { } target || !string.Equals(StoragePath.FullName(target), path.SharedSource, _comparison))
        {
            throw new IOException("A newly created shared link changed before cleanup. It was left untouched.");
        }
    }

    /// <summary>Validates an explicitly selected root without following any ancestor link.</summary>
    /// <param name="root">The original project or worktree root.</param>
    /// <returns>The canonical absolute directory.</returns>
    /// <exception cref="IOException">The selected root is missing, linked or not absolute.</exception>
    private static string CheckRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            throw new IOException("Select existing absolute project and worktree folders.");
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(root));
        CheckAncestors(full);
        RequireDirectory(File.GetAttributes(full));
        return full;
    }

    /// <summary>Checks an existing source path and every original ancestor.</summary>
    /// <param name="path">The existing source.</param>
    /// <returns>The regular source attributes.</returns>
    /// <exception cref="IOException">A link, secret or special filesystem entry was selected.</exception>
    private static FileAttributes CheckSource(string path)
    {
        CheckAncestors(path);
        CheckComponent(Path.GetFileName(path));
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Device) != 0)
        {
            throw new IOException("Special filesystem devices cannot be copied or shared into a worktree.");
        }

        return attributes;
    }

    /// <summary>Rejects links and reserved private directories before filesystem access.</summary>
    /// <param name="path">An existing absolute path.</param>
    /// <exception cref="IOException">A path traverses a link or private credential directory.</exception>
    private static void CheckAncestors(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0 || _privateNames.Contains(Path.GetFileName(current)))
            {
                throw new IOException("Linked paths and private credential or repository directories cannot be provisioned.");
            }
        }
    }

    /// <summary>Checks every existing target parent while allowing absent new descendants.</summary>
    /// <param name="root">The validated target root.</param>
    /// <param name="path">The planned target descendant.</param>
    /// <exception cref="IOException">The target escaped its root or crosses a file or link.</exception>
    private static void CheckDestinationParents(string root, string path)
    {
        if (!Within(path, root) || string.Equals(path, root, _comparison))
        {
            throw new IOException("Every worktree path must remain beneath the new worktree root.");
        }

        CheckAncestors(root);
        var parent = Path.GetDirectoryName(path);
        while (parent is not null && !string.Equals(parent, root, _comparison))
        {
            if (ExistingAttributes(parent) is { } attributes)
            {
                RequireDirectory(attributes);
                CheckAncestors(parent);
            }

            parent = Path.GetDirectoryName(parent);
        }
    }

    /// <summary>Checks a new leaf using link-aware attributes rather than File.Exists.</summary>
    /// <param name="path">The intended new destination.</param>
    /// <exception cref="IOException">An existing file, directory or link would be replaced.</exception>
    private static void RequireAbsent(string path)
    {
        if (ExistingAttributes(path) is not null)
        {
            throw new IOException("A selected worktree destination already exists. No existing file or directory will be overwritten.");
        }
    }

    /// <summary>Reads attributes while distinguishing a missing entry from a linked entry.</summary>
    /// <param name="path">The candidate path.</param>
    /// <returns>The entry attributes, or null when absent.</returns>
    private static FileAttributes? ExistingAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Requires an ordinary directory in an already validated path.</summary>
    /// <param name="attributes">The existing attributes.</param>
    /// <exception cref="IOException">A file or link occupies a required directory.</exception>
    private static void RequireDirectory(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("A required worktree parent is not an ordinary directory.");
        }
    }

    /// <summary>Normalizes portable relative selection syntax without resolving traversal components.</summary>
    /// <param name="relative">One explicit selection.</param>
    /// <returns>The forward-slash relative path.</returns>
    /// <exception cref="IOException">The selection is absolute, ambiguous or oversized.</exception>
    private static string NormalizeRelative(string relative)
    {
        if (relative.Length == 0 || relative.Length > MaximumPathCharacters || Path.IsPathRooted(relative) || relative.Contains(':', StringComparison.Ordinal))
        {
            throw new IOException("Select bounded project-relative paths, without absolute paths or alternate streams.");
        }

        var normalized = OperatingSystem.IsWindows() ? relative.Replace('\\', '/') : relative;
        var parts = normalized.Split('/');
        if (parts.Length > MaximumDepth)
        {
            throw new IOException("Choose project-relative selections of at most 16 path components.");
        }

        foreach (var part in parts)
        {
            CheckComponent(part);
        }

        return normalized;
    }

    /// <summary>Rejects traversal, known secrets and filesystem names with ambiguous normalization.</summary>
    /// <param name="part">One source or destination component.</param>
    /// <exception cref="IOException">The component is reserved, private or invalid.</exception>
    private static void CheckComponent(string part)
    {
        if (InvalidComponent(part) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new IOException("Worktree selections contain an unsafe path component.");
        }

        if (_privateNames.Contains(part) || part.StartsWith(".env", StringComparison.OrdinalIgnoreCase) || _privateExtensions.Contains(Path.GetExtension(part)))
        {
            throw new IOException("Credentials, secret files and repository internals cannot be copied or shared.");
        }
    }

    /// <summary>Checks a portable relative descendant with a component boundary.</summary>
    /// <param name="path">The candidate relative path.</param>
    /// <param name="root">The possible relative ancestor.</param>
    /// <returns>Whether the paths overlap by ancestry.</returns>
    private static bool RelativeWithin(string path, string root) => string.Equals(path, root, _comparison) || path.StartsWith($"{root}/", _comparison);

    /// <summary>Checks a canonical absolute descendant with a filesystem boundary.</summary>
    /// <param name="path">The candidate absolute path.</param>
    /// <param name="root">The possible ancestor.</param>
    /// <returns>Whether the path is the same entry or a descendant.</returns>
    private static bool Within(string path, string root) =>
        string.Equals(path, root, _comparison) || path.StartsWith($"{Path.TrimEndingDirectorySeparator(root)}{Path.DirectorySeparatorChar}", _comparison);

    /// <summary>One explicit owner selection.</summary>
    /// <param name="Relative">The validated relative path.</param>
    /// <param name="Shared">Whether to create an explicit link.</param>
    private readonly record struct Selection(string Relative, bool Shared);

    /// <summary>One fully validated provisioning operation.</summary>
    /// <param name="Source">The existing unlinked source.</param>
    /// <param name="Destination">The absent destination.</param>
    /// <param name="Directory">Whether this entry is a directory.</param>
    /// <param name="Shared">Whether to create a link rather than a copy.</param>
    /// <param name="Length">The exact bounded copied byte count.</param>
    private readonly record struct Entry(string Source, string Destination, bool Directory, bool Shared, long Length);

    /// <summary>One owned path that may be removed after a failed provisioning attempt.</summary>
    /// <param name="Path">The exact created path.</param>
    /// <param name="Directory">Whether to use nonrecursive directory removal.</param>
    /// <param name="SharedSource">The expected link target, or null for an ordinary copied entry.</param>
    private readonly record struct CreatedPath(string Path, bool Directory, string? SharedSource);

    /// <summary>Tracks one complete preflight's entry and byte budgets.</summary>
    private sealed class Budget
    {
        /// <summary>The largest copied file.</summary>
        private const int MaximumFileBytes = 16 * 1024 * 1024;

        /// <summary>The maximum total copied bytes.</summary>
        private const long MaximumCopyBytes = 64L * 1024 * 1024;

        /// <summary>The number of inspected entries.</summary>
        private int _entries;

        /// <summary>The bytes that would be copied.</summary>
        private long _bytes;

        /// <summary>Counts one existing source entry.</summary>
        /// <exception cref="IOException">The selected trees exceed the entry budget.</exception>
        public void Visit()
        {
            _entries++;
            if (_entries > MaximumEntries)
            {
                throw new IOException("The selected worktree paths exceed 4,096 source entries.");
            }
        }

        /// <summary>Counts copied bytes without reading source content during preflight.</summary>
        /// <param name="length">The existing file length.</param>
        /// <exception cref="IOException">A source or combined copy is oversized.</exception>
        public void Copy(long length)
        {
            if (length > MaximumFileBytes || length > MaximumCopyBytes - _bytes)
            {
                throw new IOException("Copy at most 16 MiB per file and 64 MiB across the selected worktree paths.");
            }

            _bytes += length;
        }
    }
}
