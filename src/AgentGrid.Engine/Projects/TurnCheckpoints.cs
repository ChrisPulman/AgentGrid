// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Captures bounded regular files and restores only paths whose completed baseline still matches.</summary>
internal static class TurnCheckpoints
{
    /// <summary>The largest regular file retained.</summary>
    internal const int MaxFileBytes = 1024 * 1024;

    /// <summary>The largest combined file content retained per turn.</summary>
    private const int MaxBytes = 8 * MaxFileBytes;

    /// <summary>The most completed turns retained in a repository.</summary>
    private const int Limit = 20;

    /// <summary>The largest retained conversation context.</summary>
    private const int MaxContext = 64 * 1024;

    /// <summary>The most supported files in a captured project.</summary>
    private const int MaxFiles = 2000;

    /// <summary>The largest encoded record, including both file versions.</summary>
    private const int MaxRecordBytes = 24 * MaxFileBytes;

    /// <summary>The name of the local checkpoint folder.</summary>
    private const string StoreName = "agentgrid-turns";

    /// <summary>The problem reported for an oversized record.</summary>
    private const string RecordTooLarge = "The checkpoint exceeds its record size limit.";

    /// <summary>The durable record name pattern.</summary>
    private const string RecordPattern = "*.json";

    /// <summary>Captures the beginning of a turn without changing the index or executing Git filters.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="history">The preceding conversation.</param>
    /// <param name="token">Stops capture.</param>
    /// <param name="hostId">The originating node.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="rememberFolder">Registers storage before writing backup bytes.</param>
    /// <returns>The checkpoint.</returns>
    /// <exception cref="InvalidOperationException">The context exceeds the retention limit.</exception>
    internal static async Task<Guid> BeginAsync(
        string root,
        Guid taskId,
        string history,
        CancellationToken token,
        Guid hostId = default,
        TimeProvider? clock = null,
        Action<string>? rememberFolder = null)
    {
        if (history.Length > MaxContext)
        {
            throw new InvalidOperationException("The conversation exceeds the checkpoint context limit. The original history remains retained.");
        }

        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        rememberFolder?.Invoke(folder);
        var record = new CheckpointRecord
        {
            Turn = new() { Id = Guid.NewGuid(), TaskId = taskId, Created = (clock ?? TimeProvider.System).GetUtcNow(), History = history },
            Root = SystemPaths.Normalize(root),
            HostId = hostId,
            Machine = Environment.MachineName,
            Before = await ReadFilesAsync(root, token).ConfigureAwait(false),
        };
        await SaveAsync(folder, record, token).ConfigureAwait(false);
        var old = Directory.GetFiles(folder, RecordPattern);
        Array.Sort(old, static (left, right) => File.GetLastWriteTimeUtc(right).CompareTo(File.GetLastWriteTimeUtc(left)));
        for (var index = Limit; index < old.Length; index++)
        {
            File.Delete(old[index]);
        }

        return record.Turn.Id;
    }

    /// <summary>Removes a task's local checkpoint copies only after explicit deletion.</summary>
    /// <param name="folder">The registered checkpoint folder.</param>
    /// <param name="taskId">The deleted task.</param>
    /// <param name="hostId">The owning node.</param>
    /// <exception cref="InvalidOperationException">A checkpoint record is damaged.</exception>
    internal static void Forget(string folder, Guid taskId, Guid hostId)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        using var guard = new FileStream(Path.Combine(folder, "restore.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        foreach (var path in Directory.GetFiles(folder, RecordPattern))
        {
            if (new FileInfo(path).Length > MaxRecordBytes)
            {
                throw new InvalidOperationException(RecordTooLarge);
            }

            var record = JsonSerializer.Deserialize(File.ReadAllBytes(path), CheckpointJsonContext.Default.CheckpointRecord)
                ?? throw new InvalidOperationException("The checkpoint is damaged.");
            if (record.Turn.TaskId != taskId)
            {
                continue;
            }

            if (!IsOwner(record, record.Root, hostId))
            {
                throw new InvalidOperationException("Checkpoint copies belong to another node or computer. Reconnect their original identity before deletion.");
            }

            File.Delete(path);
        }

        foreach (var path in Directory.GetFiles(folder, $"{taskId:N}.*.tmp"))
        {
            File.Delete(path);
        }
    }

    /// <summary>Seals a turn after every writer has stopped.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="id">The checkpoint.</param>
    /// <param name="token">Stops capture.</param>
    /// <returns>The operation.</returns>
    internal static async Task CompleteAsync(string root, Guid id, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        var record = await LoadAsync(folder, id, token).ConfigureAwait(false);
        var after = await ReadFilesAsync(root, token).ConfigureAwait(false);
        var all = new HashSet<string>(record.Before.Keys, StringComparer.Ordinal);
        all.UnionWith(after.Keys);
        var paths = new List<string>();
        var beforeChanged = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var afterChanged = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var path in all)
        {
            if (Equal(record.Before.GetValueOrDefault(path), after.GetValueOrDefault(path)))
            {
                continue;
            }

            paths.Add(path);
            if (record.Before.TryGetValue(path, out var beforeBytes))
            {
                beforeChanged.Add(path, beforeBytes);
            }

            if (after.TryGetValue(path, out var afterBytes))
            {
                afterChanged.Add(path, afterBytes);
            }
        }

        record = record with
        {
            Before = beforeChanged,
            After = afterChanged,
            Turn = record.Turn with { Paths = [.. paths], IsComplete = true },
        };
        await SaveAsync(folder, record, token).ConfigureAwait(false);
    }

    /// <summary>Lists locally retained turns for a task.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="token">Stops reading.</param>
    /// <param name="hostId">The originating node.</param>
    /// <returns>The newest turns first.</returns>
    /// <exception cref="InvalidOperationException">A record name is invalid.</exception>
    internal static async Task<TurnCheckpoint[]> ListAsync(string root, Guid taskId, CancellationToken token, Guid hostId = default)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        var turns = new List<TurnCheckpoint>();
        foreach (var path in Directory.GetFiles(folder, RecordPattern))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id))
            {
                throw new InvalidOperationException("The checkpoint directory contains an invalid record name.");
            }

            var record = await LoadAsync(folder, id, token).ConfigureAwait(false);
            if (IsOwner(record, root, hostId) && record.Turn.TaskId == taskId)
            {
                turns.Add(record.Turn with { History = string.Empty });
            }
        }

        turns.Sort(static (left, right) => right.Created.CompareTo(left.Created));
        return [.. turns];
    }

    /// <summary>Checks a selection and optionally restores its exact bytes. External effects and Git state are excluded.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="id">The checkpoint.</param>
    /// <param name="paths">The selected paths.</param>
    /// <param name="apply">Whether this is the confirmed restore.</param>
    /// <param name="token">Stops the operation before writes.</param>
    /// <param name="hostId">The originating node.</param>
    /// <returns>The retained conversation position.</returns>
    /// <exception cref="InvalidOperationException">The baseline or owner does not match.</exception>
    internal static async Task<TurnCheckpoint> RestoreAsync(string root, Guid id, string[] paths, bool apply, CancellationToken token, Guid hostId = default)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        await using var guard = new FileStream(Path.Combine(folder, "restore.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var record = await LoadAsync(folder, id, token).ConfigureAwait(false);
        if (!IsOwner(record, root, hostId) || !record.Turn.IsComplete)
        {
            throw new InvalidOperationException("This turn has no completed checkpoint on this host and folder.");
        }

        await ValidateAsync(root, record, paths, token).ConfigureAwait(false);

        token.ThrowIfCancellationRequested();
        if (apply)
        {
            // All paths are validated before the first write. The durable record remains available after failure.
            foreach (var path in new HashSet<string>(paths, StringComparer.Ordinal))
            {
                var full = SafePath(root, path);
                if (record.Before.TryGetValue(path, out var content))
                {
                    _ = Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    await ReplaceFileAsync(full, content).ConfigureAwait(false);
                }
                else
                {
                    File.Delete(full);
                }
            }
        }

        return record.Turn;
    }

    /// <summary>Replaces one directory entry without writing through another hard link to the old file.</summary>
    /// <param name="path">The validated destination.</param>
    /// <param name="content">The checkpoint bytes.</param>
    /// <returns>The operation.</returns>
    private static async Task ReplaceFileAsync(string path, byte[] content)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".agentgrid-restore-{Guid.NewGuid():N}.tmp");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.Asynchronous | FileOptions.WriteThrough };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            await using (var stream = new FileStream(temporary, options))
            {
                await stream.WriteAsync(content, CancellationToken.None).ConfigureAwait(false);
                await stream.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }

            if (!OperatingSystem.IsWindows() && File.Exists(path))
            {
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(path));
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Checks the complete selection before any bytes are written.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="record">The completed record.</param>
    /// <param name="paths">The selected files.</param>
    /// <param name="token">Stops checking.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">A path changed or is unsupported.</exception>
    private static async Task ValidateAsync(string root, CheckpointRecord record, string[] paths, CancellationToken token)
    {
        foreach (var path in paths)
        {
            if (Array.IndexOf(record.Turn.Paths, path) < 0)
            {
                throw new InvalidOperationException("A selected path does not belong to this turn.");
            }

            var full = SafePath(root, path);
            if (Directory.Exists(full) || (File.Exists(full) && new FileInfo(full).Length > MaxFileBytes))
            {
                throw new InvalidOperationException($"Restore refused because {path} is no longer a supported regular file.");
            }

            var actual = File.Exists(full) ? await File.ReadAllBytesAsync(full, token).ConfigureAwait(false) : null;
            if (!Equal(actual, record.After.GetValueOrDefault(path)))
            {
                throw new InvalidOperationException($"Restore refused because {path} changed after the turn.");
            }
        }
    }

    /// <summary>Binds records to the original node, computer and absolute folder.</summary>
    /// <param name="record">The record.</param>
    /// <param name="root">The repository root.</param>
    /// <param name="hostId">The node.</param>
    /// <returns>Whether the owner matches.</returns>
    private static bool IsOwner(CheckpointRecord record, string root, Guid hostId) =>
        record.HostId == hostId && string.Equals(record.Root, SystemPaths.Normalize(root), StringComparison.Ordinal)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(record.Machine), Encoding.UTF8.GetBytes(Environment.MachineName));

    /// <summary>Checks that a path cannot traverse a link or leave the repository.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The relative file.</param>
    /// <returns>The validated absolute path.</returns>
    /// <exception cref="InvalidOperationException">The path is unsafe.</exception>
    private static string SafePath(string root, string path)
    {
        if (Path.IsPathRooted(path))
        {
            throw new InvalidOperationException("Unsupported checkpoint path.");
        }

        foreach (var part in path.Split('/', '\\'))
        {
            if (IsUnsafeSegment(part))
            {
                throw new InvalidOperationException("Unsupported checkpoint path.");
            }
        }

        var full = Path.GetFullPath(Path.Combine(root, path));
        for (var current = full; current.Length >= root.Length; current = Path.GetDirectoryName(current)!)
        {
            if (IsLink(current))
            {
                throw new InvalidOperationException("Checkpoint paths cannot contain symbolic links.");
            }

            if (string.Equals(current, Path.GetFullPath(root), StringComparison.Ordinal))
            {
                return full;
            }
        }

        throw new InvalidOperationException("Checkpoint path is outside the repository.");
    }

    /// <summary>Excludes traversal and Git metadata regardless of filesystem case rules.</summary>
    /// <param name="part">One relative path segment.</param>
    /// <returns>Whether the segment is unsupported.</returns>
    private static bool IsUnsafeSegment(string part) => part is "." or ".." or "" || string.Equals(part, ".git", StringComparison.OrdinalIgnoreCase);

    /// <summary>Recognizes symbolic links, including links whose targets are missing.</summary>
    /// <param name="path">The path.</param>
    /// <returns>Whether the path redirects access.</returns>
    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null
        || ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0);

    /// <summary>Reads Git's supported file names as exact regular file bytes.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The supported bytes.</returns>
    /// <exception cref="InvalidOperationException">Files exceed supported types or retention limits.</exception>
    private static async Task<Dictionary<string, byte[]>> ReadFilesAsync(string root, CancellationToken token)
    {
        var names = await Git.ReadAsync(root, ["ls-files", "-z", "--cached", "--others", "--exclude-standard"], token).ConfigureAwait(false);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long size = 0;
        foreach (var path in new HashSet<string>(names.Split('\0', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal))
        {
            var full = SafePath(root, path);
            if (Directory.Exists(full))
            {
                throw new InvalidOperationException("Submodules and directories are not supported by turn checkpoints.");
            }

            if (!File.Exists(full))
            {
                continue;
            }

            var length = new FileInfo(full).Length;
            size += length;
            if (length > MaxFileBytes || size > MaxBytes || files.Count >= MaxFiles)
            {
                throw new InvalidOperationException("The project exceeds turn checkpoint retention limits.");
            }

            files.Add(path, await File.ReadAllBytesAsync(full, token).ConfigureAwait(false));
        }

        return files;
    }

    /// <summary>Compares exact bytes including absence.</summary>
    /// <param name="left">The first content.</param>
    /// <param name="right">The other content.</param>
    /// <returns>Whether they match.</returns>
    private static bool Equal(byte[]? left, byte[]? right) => left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);

    /// <summary>Finds storage local to this worktree.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="token">Stops the lookup.</param>
    /// <returns>The local metadata folder.</returns>
    private static async Task<string> FolderAsync(string root, CancellationToken token)
    {
        var git = await Git.ReadAsync(root, ["rev-parse", "--absolute-git-dir"], token).ConfigureAwait(false);
        var folder = Path.Combine(git, StoreName);
        PrivateFile.CreateFolder(folder);
        return folder;
    }

    /// <summary>Reads a durable checkpoint.</summary>
    /// <param name="folder">The metadata folder.</param>
    /// <param name="id">The checkpoint.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The durable record.</returns>
    /// <exception cref="InvalidOperationException">The record is damaged or exceeds its size limit.</exception>
    private static async Task<CheckpointRecord> LoadAsync(string folder, Guid id, CancellationToken token)
    {
        var path = Path.Combine(folder, $"{id:N}.json");
        if (new FileInfo(path).Length > MaxRecordBytes)
        {
            throw new InvalidOperationException(RecordTooLarge);
        }

        var content = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        var record = JsonSerializer.Deserialize(content, CheckpointJsonContext.Default.CheckpointRecord);
        return record is { Turn: not null, Before: not null, After: not null } && record.Turn.Id == id
            ? record
            : throw new InvalidOperationException("The checkpoint is damaged.");
    }

    /// <summary>Replaces a record after writing all its bytes to a temporary file.</summary>
    /// <param name="folder">The metadata folder.</param>
    /// <param name="record">The record.</param>
    /// <param name="token">Stops writing before replacement.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">The encoded record exceeds its retention limit.</exception>
    private static async Task SaveAsync(string folder, CheckpointRecord record, CancellationToken token)
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(record, CheckpointJsonContext.Default.CheckpointRecord);
        if (content.Length > MaxRecordBytes)
        {
            throw new InvalidOperationException(RecordTooLarge);
        }

        var path = Path.Combine(folder, $"{record.Turn.Id:N}.json");
        var temporary = Path.Combine(folder, $"{record.Turn.TaskId:N}.{record.Turn.Id:N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, content, token).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
