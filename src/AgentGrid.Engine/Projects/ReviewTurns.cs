// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Reviews immutable local checkpoints without changing the repository or revealing history.</summary>
internal static class ReviewTurns
{
    /// <summary>The largest encoded retained record.</summary>
    private const int MaxRecordBytes = 24 * TurnCheckpoints.MaxFileBytes;

    /// <summary>The largest complete text patch.</summary>
    private const int MaxPatchBytes = 400_000;

    /// <summary>The displayed identity prefix length.</summary>
    private const int IdentityLength = 8;

    /// <summary>The stream buffer size.</summary>
    private const int BufferSize = 4096;

    /// <summary>The largest decoded content total.</summary>
    private const int MaxContentBytes = 16 * TurnCheckpoints.MaxFileBytes;

    /// <summary>The strict decoder used to distinguish text from arbitrary bytes.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Lists all completed turns belonging to this host and repository.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="host">The local host identity.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The newest completed turns first.</returns>
    internal static async Task<ReviewTurn[]> ListAsync(string root, Guid host, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var turns = new List<(DateTimeOffset Created, ReviewTurn Turn)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
        {
            var record = await LoadAsync(path, token).ConfigureAwait(false);
            if (!Owns(record, root, host) || !record.Turn.IsComplete)
            {
                continue;
            }

            Validate(record);
            turns.Add((record.Turn.Created, new()
            {
                Id = record.Turn.Id,
                TaskId = record.Turn.TaskId,
                Paths = [.. record.Turn.Paths],
                Label = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{record.Turn.Created:yyyy-MM-dd HH:mm:ss} · {record.Turn.TaskId.ToString("N")[..IdentityLength]} · {record.Turn.Id.ToString("N")[..IdentityLength]}"),
            }));
        }

        turns.Sort(static (left, right) => right.Created.CompareTo(left.Created));
        var result = new ReviewTurn[turns.Count];
        for (var index = 0; index < turns.Count; index++)
        {
            result[index] = turns[index].Turn;
        }

        return result;
    }

    /// <summary>Compares the selected retained versions, even after the live file changes.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="host">The local host identity.</param>
    /// <param name="turn">The selected completed turn.</param>
    /// <param name="path">The selected relative path.</param>
    /// <param name="ignoreWhitespace">Whether to ignore whitespace differences.</param>
    /// <param name="token">Stops reading or Git.</param>
    /// <returns>The bounded comparison.</returns>
    /// <exception cref="InvalidOperationException">The selection is stale, foreign, unsafe or oversized.</exception>
    internal static async Task<ReviewTurnDiff> CompareAsync(string root, Guid host, ReviewTurn turn, string path, bool ignoreWhitespace, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        var recordPath = Path.Combine(folder, $"{turn.Id:N}.json");
        if (!File.Exists(recordPath))
        {
            throw new InvalidOperationException("The selected checkpoint is no longer retained. Refresh the turn list.");
        }

        var record = await LoadAsync(recordPath, token).ConfigureAwait(false);
        RequireSelection(record, root, host, turn, path);
        var before = record.Before.GetValueOrDefault(path);
        var after = record.After.GetValueOrDefault(path);
        return !IsText(before) || !IsText(after)
            ? Binary(path, before, after)
            : await CompareTextAsync(before, after, ignoreWhitespace, token).ConfigureAwait(false);
    }

    /// <summary>Compares retained UTF-8 text in private temporary files.</summary>
    /// <param name="before">The starting bytes.</param>
    /// <param name="after">The completed bytes.</param>
    /// <param name="ignoreWhitespace">Whether to ignore whitespace.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The complete bounded diff.</returns>
    /// <exception cref="InvalidOperationException">Git could not compare the retained versions.</exception>
    private static async Task<ReviewTurnDiff> CompareTextAsync(byte[]? before, byte[]? after, bool ignoreWhitespace, CancellationToken token)
    {
        var directory = Directory.CreateTempSubdirectory("agentgrid-review-");
        try
        {
            // macOS places temporary files beneath /var, an alias for /private/var.
            // Resolve only the system parent, keeping the generated leaf subject to link checks.
            var root = Path.Combine(BranchWorktrees.PhysicalPath(directory.Parent!.FullName), directory.Name);
            RequireUnlinked(root);
            PrivateFile.CreateFolder(root);
            var left = Path.Combine(root, "before");
            var right = Path.Combine(root, "after");
            var output = Path.Combine(root, "patch");
            PrivateFile.Write(left, before ?? []);
            PrivateFile.Write(right, after ?? []);
            string[] whitespace = ignoreWhitespace ? ["--ignore-all-space", "--ignore-blank-lines"] : [];
            var result = await Git.RunAsync(
                root,
                ["diff", "--no-index", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", .. whitespace, $"--output={output}", "--", "before", "after"],
                token).ConfigureAwait(false);
            if (result.Code is not (0 or 1))
            {
                throw new InvalidOperationException("Git could not compare the retained file versions.");
            }

            var bytes = await ReadBoundedAsync(output, MaxPatchBytes, token).ConfigureAwait(false);
            return new() { Patch = _utf8.GetString(bytes), Before = before, After = after };
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>Resolves existing worktree-local storage without creating it.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The unlinked storage path.</returns>
    private static async Task<string> FolderAsync(string root, CancellationToken token)
    {
        var git = await Git.ReadAsync(root, ["rev-parse", "--absolute-git-dir"], token).ConfigureAwait(false);
        var folder = Path.Combine(git, "agentgrid-turns");
        RequireUnlinked(folder);
        return folder;
    }

    /// <summary>Reads and checks the durable record identity.</summary>
    /// <param name="path">The record file.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The retained record.</returns>
    /// <exception cref="InvalidOperationException">The record identity is damaged.</exception>
    private static async Task<CheckpointRecord> LoadAsync(string path, CancellationToken token)
    {
        var content = await ReadBoundedAsync(path, MaxRecordBytes, token).ConfigureAwait(false);
        var record = JsonSerializer.Deserialize(content, CheckpointJsonContext.Default.CheckpointRecord);
        if (record is not { Turn: not null, Before: not null, After: not null } || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)
            || id == Guid.Empty || record.Turn.Id != id || record.Turn.TaskId == Guid.Empty)
        {
            throw new InvalidOperationException("The checkpoint identity is damaged.");
        }

        return record;
    }

    /// <summary>Reads a regular file with a bound enforced on the open handle.</summary>
    /// <param name="path">The file.</param>
    /// <param name="limit">The byte limit.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The complete bytes.</returns>
    /// <exception cref="InvalidOperationException">The data exceeds the limit.</exception>
    private static async Task<byte[]> ReadBoundedAsync(string path, int limit, CancellationToken token)
    {
        RequireUnlinked(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, FileOptions.Asynchronous);
        if (stream.Length > limit)
        {
            throw new InvalidOperationException("The retained comparison exceeds its size limit.");
        }

        var bytes = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>Checks host, machine and repository ownership.</summary>
    /// <param name="record">The durable record.</param>
    /// <param name="root">The repository.</param>
    /// <param name="host">The host.</param>
    /// <returns>Whether the record is local.</returns>
    private static bool Owns(CheckpointRecord record, string root, Guid host) => record.HostId == host
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(record.Machine), Encoding.UTF8.GetBytes(Environment.MachineName))
        && string.Equals(record.Root, SystemPaths.Normalize(root), StringComparison.Ordinal);

    /// <summary>Checks paths and decoded sizes before exposing file data.</summary>
    /// <param name="record">The completed record.</param>
    /// <exception cref="InvalidOperationException">The record contains unsupported paths or bytes.</exception>
    private static void Validate(CheckpointRecord record)
    {
        var paths = record.Turn.Paths;
        const int MaxPaths = 2000;
        if (paths is null || paths.Length > MaxPaths)
        {
            throw new InvalidOperationException("The checkpoint paths are damaged.");
        }

        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (!unique.Add(path) || !IsSafePath(path) || (!record.Before.ContainsKey(path) && !record.After.ContainsKey(path)))
            {
                throw new InvalidOperationException("The checkpoint paths are damaged.");
            }
        }

        var total = ValidateContent(record.Before, unique) + ValidateContent(record.After, unique);
        if (total > MaxContentBytes)
        {
            throw new InvalidOperationException("The checkpoint data is oversized.");
        }
    }

    /// <summary>Checks decoded content against the declared path set.</summary>
    /// <param name="files">The retained content.</param>
    /// <param name="paths">The declared paths.</param>
    /// <returns>The decoded size.</returns>
    /// <exception cref="InvalidOperationException">A file is unsupported.</exception>
    private static long ValidateContent(Dictionary<string, byte[]> files, HashSet<string> paths)
    {
        long total = 0;
        foreach (var entry in files)
        {
            if (!paths.Contains(entry.Key) || entry.Value is null || entry.Value.Length > TurnCheckpoints.MaxFileBytes)
            {
                throw new InvalidOperationException("The checkpoint file is damaged or oversized.");
            }

            total += entry.Value.Length;
        }

        return total;
    }

    /// <summary>Checks a relative path without accessing its live file.</summary>
    /// <param name="path">The stored path.</param>
    /// <returns>Whether the path is supported.</returns>
    private static bool IsSafePath(string path)
    {
        if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path) || path.Contains(':'))
        {
            return false;
        }

        foreach (var part in path.Split('/', '\\'))
        {
            if (part is "" or "." or ".." || string.Equals(part, ".git", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks the selected immutable record against its local identity.</summary>
    /// <param name="record">The retained record.</param>
    /// <param name="root">The repository.</param>
    /// <param name="host">The host.</param>
    /// <param name="turn">The selected turn.</param>
    /// <param name="path">The selected file.</param>
    /// <exception cref="InvalidOperationException">The selection is stale or foreign.</exception>
    private static void RequireSelection(CheckpointRecord record, string root, Guid host, ReviewTurn turn, string path)
    {
        Validate(record);
        if (!Owns(record, root, host) || !record.Turn.IsComplete || record.Turn.TaskId != turn.TaskId)
        {
            throw new InvalidOperationException("The selected checkpoint does not belong to this host, repository and task.");
        }

        if (!record.Turn.Paths.AsSpan().SequenceEqual(turn.Paths) || Array.IndexOf(record.Turn.Paths, path) < 0)
        {
            throw new InvalidOperationException("The selected checkpoint paths changed. Refresh the turn list.");
        }
    }

    /// <summary>Returns binary image bytes only for supported image extensions.</summary>
    /// <param name="path">The relative path.</param>
    /// <param name="before">The starting bytes.</param>
    /// <param name="after">The completed bytes.</param>
    /// <returns>The binary diagnostic and optional images.</returns>
    private static ReviewTurnDiff Binary(string path, byte[]? before, byte[]? after)
    {
        string[] extensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"];
        var image = Array.IndexOf(extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        return new() { Patch = "Binary file contents are not displayed.", Before = image ? before : null, After = image ? after : null };
    }

    /// <summary>Recognizes UTF-8 text without NUL characters.</summary>
    /// <param name="bytes">The retained bytes or absence.</param>
    /// <returns>Whether text preview is supported.</returns>
    private static bool IsText(byte[]? bytes)
    {
        try
        {
            if (bytes is null)
            {
                return true;
            }

            foreach (var value in _utf8.GetString(bytes))
            {
                if (char.IsControl(value) && value is not ('\r' or '\n' or '\t'))
                {
                    return false;
                }
            }

            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Rejects symbolic links anywhere in the storage ancestry.</summary>
    /// <param name="path">The storage path.</param>
    /// <exception cref="InvalidOperationException">Storage redirects through a link.</exception>
    private static void RequireUnlinked(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null || ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new InvalidOperationException("Checkpoint storage cannot contain symbolic links.");
            }
        }
    }
}
