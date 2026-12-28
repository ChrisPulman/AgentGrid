// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Coordinates group checkpoints with durable branch and commit identity.</summary>
internal static class GroupCheckpoints
{
    /// <summary>The largest encoded checkpoint record.</summary>
    private const int MaxRecordBytes = 24 * TurnCheckpoints.MaxFileBytes;

    /// <summary>Finds the latest local checkpoint.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="group">The group.</param>
    /// <param name="host">The host.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The latest checkpoint.</returns>
    internal static async Task<TurnCheckpoint?> LatestAsync(string root, Guid group, Guid host, CancellationToken token)
    {
        var folder = await FolderAsync(root, token, false).ConfigureAwait(false);
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var record = await ReadAsync(folder, root, group, host, token).ConfigureAwait(false);
        return record is null ? null : record.Turn with { History = string.Empty };
    }

    /// <summary>Captures a baseline without replacing unfinished work.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="group">The group.</param>
    /// <param name="host">The host.</param>
    /// <param name="token">Stops capture.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">An unfinished checkpoint exists.</exception>
    internal static async Task BeginAsync(string root, Guid group, Guid host, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        await using var guard = Lock(folder);
        var latest = await ReadAsync(folder, root, group, host, token).ConfigureAwait(false);
        if (latest is { Turn.IsComplete: false })
        {
            throw new InvalidOperationException("The group already has an incomplete checkpoint.");
        }

        var identity = await IdentityAsync(root, token).ConfigureAwait(false);
        _ = await TurnCheckpoints.BeginAsync(root, group, identity, token, host).ConfigureAwait(false);
        await RequireIdentityAsync(root, identity, token).ConfigureAwait(false);
    }

    /// <summary>Seals only the latest pending checkpoint.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="group">The group.</param>
    /// <param name="host">The host.</param>
    /// <param name="token">Stops capture.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">No pending checkpoint exists.</exception>
    internal static async Task SealAsync(string root, Guid group, Guid host, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        await using var guard = Lock(folder);
        var latest = await ReadAsync(folder, root, group, host, token).ConfigureAwait(false);
        if (latest is not { Turn.IsComplete: false })
        {
            throw new InvalidOperationException("The group has no pending checkpoint to seal.");
        }

        await RequireIdentityAsync(root, latest.Turn.History, token).ConfigureAwait(false);
        await TurnCheckpoints.CompleteAsync(root, latest.Turn.Id, token).ConfigureAwait(false);
        await RequireIdentityAsync(root, latest.Turn.History, token).ConfigureAwait(false);
    }

    /// <summary>Validates or restores every changed path in the latest sealed checkpoint.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="group">The group.</param>
    /// <param name="host">The host.</param>
    /// <param name="id">The reviewed checkpoint.</param>
    /// <param name="apply">Whether to write files.</param>
    /// <param name="token">Stops validation.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">The reviewed checkpoint is stale.</exception>
    internal static async Task RestoreAsync(string root, Guid group, Guid host, Guid id, bool apply, CancellationToken token)
    {
        var folder = await FolderAsync(root, token).ConfigureAwait(false);
        await using var guard = Lock(folder);
        var latest = await ReadAsync(folder, root, group, host, token).ConfigureAwait(false);
        if (latest is not { Turn.IsComplete: true } || latest.Turn.Id != id)
        {
            throw new InvalidOperationException("Only the group's latest sealed checkpoint can be restored. Refresh the preview.");
        }

        await RequireIdentityAsync(root, latest.Turn.History, token).ConfigureAwait(false);
        _ = await TurnCheckpoints.RestoreAsync(root, id, latest.Turn.Paths, apply, token, host).ConfigureAwait(false);
    }

    /// <summary>Reads the latest group record before verifying its owner.</summary>
    /// <param name="folder">Checkpoint storage.</param>
    /// <param name="root">The repository.</param>
    /// <param name="group">The group.</param>
    /// <param name="host">The host.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The latest record.</returns>
    /// <exception cref="InvalidOperationException">A record is damaged or belongs elsewhere.</exception>
    private static async Task<CheckpointRecord?> ReadAsync(string folder, string root, Guid group, Guid host, CancellationToken token)
    {
        CheckpointRecord? latest = null;
        foreach (var path in Directory.GetFiles(folder, "*.json"))
        {
            var record = await LoadAsync(path, token).ConfigureAwait(false);
            if (record.Turn.TaskId == group && (latest is null || record.Turn.Created > latest.Turn.Created))
            {
                latest = record;
            }
        }

        if (latest is not null && !IsOwner(latest, root, host))
        {
            throw new InvalidOperationException("The group's checkpoint belongs to another host, computer or folder.");
        }

        return latest;
    }

    /// <summary>Validates a durable record before reading it.</summary>
    /// <param name="path">The checkpoint file path.</param>
    /// <param name="token">Stops reading.</param>
    /// <returns>The record.</returns>
    /// <exception cref="InvalidOperationException">The record is damaged or oversized.</exception>
    private static async Task<CheckpointRecord> LoadAsync(string path, CancellationToken token)
    {
        RequireUnlinked(path);
        if (new FileInfo(path).Length > MaxRecordBytes)
        {
            throw new InvalidOperationException("The checkpoint exceeds its record size limit.");
        }

        var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        var record = JsonSerializer.Deserialize(bytes, CheckpointJsonContext.Default.CheckpointRecord)
            ?? throw new InvalidOperationException("The checkpoint is damaged.");
        if (record.Turn is null || !Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var id) || record.Turn.Id != id)
        {
            throw new InvalidOperationException("The checkpoint identity is damaged.");
        }

        return record;
    }

    /// <summary>Checks durable ownership.</summary>
    /// <param name="record">The checkpoint.</param>
    /// <param name="root">The repository.</param>
    /// <param name="host">The host.</param>
    /// <returns>Whether all ownership fields match.</returns>
    private static bool IsOwner(CheckpointRecord record, string root, Guid host) => record.HostId == host
        && record.Root == SystemPaths.Normalize(root)
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(record.Machine), Encoding.UTF8.GetBytes(Environment.MachineName));

    /// <summary>Finds worktree-local storage.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="token">Stops Git.</param>
    /// <param name="create">Whether to create storage.</param>
    /// <returns>The storage folder.</returns>
    private static async Task<string> FolderAsync(string root, CancellationToken token, bool create = true)
    {
        var git = await Git.ReadAsync(root, ["rev-parse", "--absolute-git-dir"], token).ConfigureAwait(false);
        var folder = Path.Combine(git, "agentgrid-turns");
        RequireUnlinked(folder);
        if (create)
        {
            PrivateFile.CreateFolder(folder);
        }

        return folder;
    }

    /// <summary>Serializes group operations independently of the underlying restore lock.</summary>
    /// <param name="folder">Checkpoint storage.</param>
    /// <returns>The exclusive guard.</returns>
    private static FileStream Lock(string folder)
    {
        var path = Path.Combine(folder, "groups.lock");
        RequireUnlinked(path);
        RequireUnlinked(Path.Combine(folder, "restore.lock"));
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Rejects storage redirected through links.</summary>
    /// <param name="path">The storage entry.</param>
    /// <exception cref="InvalidOperationException">A storage path is linked.</exception>
    private static void RequireUnlinked(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null
                || ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new InvalidOperationException("Checkpoint storage cannot contain symbolic links.");
            }
        }
    }

    /// <summary>Captures branch and commit identity, including unborn and detached states.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The durable context stored in the existing checkpoint.</returns>
    private static async Task<string> IdentityAsync(string root, CancellationToken token)
    {
        var head = await Snapshot.FindHeadAsync(root, token).ConfigureAwait(false);
        var branch = await Git.RunAsync(root, ["symbolic-ref", "--quiet", "HEAD"], token).ConfigureAwait(false);
        return $"group-checkpoint-v1\n{head}\n{(branch.IsSuccess ? branch.Output.TrimEnd() : "detached")}";
    }

    /// <summary>Refuses branch or commit drift.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="expected">The captured identity.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="InvalidOperationException">The identity changed.</exception>
    private static async Task RequireIdentityAsync(string root, string expected, CancellationToken token)
    {
        if (await IdentityAsync(root, token).ConfigureAwait(false) != expected)
        {
            throw new InvalidOperationException("The repository branch or commit changed after checkpoint capture. Return to the original revision before continuing.");
        }
    }
}
