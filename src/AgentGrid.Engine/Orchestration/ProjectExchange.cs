// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Orchestration;

/// <summary>
/// Gives nodes on any host the project as it is now, and merges what they changed back into the user's folder.
/// The changes stay uncommitted, so the user decides what to do with them.
/// </summary>
/// <param name="projectId">The project.</param>
/// <param name="hostId">This host.</param>
/// <param name="root">The top folder of the repository on this host.</param>
/// <param name="inner">The folder the user opened, relative to the top folder.</param>
/// <param name="files">The files that travel between hosts.</param>
internal sealed class ProjectExchange(
    Guid projectId,
    Guid hostId,
    string root,
    string inner,
    FileStore files) : IDisposable
{
    /// <summary>The most files to name in a note.</summary>
    private const int MaxNamed = 30;

    /// <summary>Lets one snapshot or merge work on the folder at a time.</summary>
    private readonly SemaphoreSlim _folder = new(1, 1);

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _folder.Dispose();

    /// <summary>Opens the project of a task.</summary>
    /// <param name="state">The task.</param>
    /// <param name="files">The files that travel between hosts.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The exchange, or <see langword="null"/> when the task has no project in a repository.</returns>
    internal static async Task<ProjectExchange?> OpenAsync(TaskState state, FileStore files, CancellationToken cancellationToken)
    {
        var folder = state.ProjectFolder;
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var root = await Repository.FindRootAsync(folder, cancellationToken).ConfigureAwait(false);
        return root.Length == 0 ? null : new(state.Request.Project!.Id, state.Leader.HostId, root, FindInner(root, folder), files);
    }

    /// <summary>Adds the project to the request for a run.</summary>
    /// <param name="request">The run.</param>
    /// <param name="commit">The state of the project.</param>
    /// <returns>The run that gets its own copy.</returns>
    internal RunRequest Extend(RunRequest request, string commit) => request with { ProjectId = projectId, Commit = commit, WorkingDirectory = inner };

    /// <summary>Gives a host the project as it is now.</summary>
    /// <param name="host">The host.</param>
    /// <param name="runId">The run that needs it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commit the run starts from.</returns>
    internal async Task<string> SendAsync(PeerHost host, Guid runId, CancellationToken cancellationToken)
    {
        var commit = await TakeAsync($"{runId:N}", cancellationToken).ConfigureAwait(false);
        var message = new WorkspaceMessage(projectId, runId) { Commit = commit };
        if (host.Member.HostId == hostId)
        {
            _ = await HostCalls.MoveAsync(host.Calls, HostCall.ImportCommit, message with { Folder = root }, cancellationToken).ConfigureAwait(false);
            return commit;
        }

        var reply = await HostCalls.MoveAsync(host.Calls, HostCall.ListCommits, message, cancellationToken).ConfigureAwait(false);
        if (reply.Known.Contains(commit))
        {
            _ = await HostCalls.MoveAsync(host.Calls, HostCall.ImportCommit, message, cancellationToken).ConfigureAwait(false);
            return commit;
        }

        var known = await Repository.FilterCommitsAsync(root, reply.Known, cancellationToken).ConfigureAwait(false);
        var file = await Workspaces.PackAsync(root, $"{runId:N}", known, files, cancellationToken).ConfigureAwait(false);
        await using (var content = files.Open(file))
        {
            await HostCalls.UploadAsync(host.Calls, file, content, cancellationToken).ConfigureAwait(false);
        }

        files.Delete(file);
        _ = await HostCalls.MoveAsync(host.Calls, HostCall.ImportCommit, message with { File = file }, cancellationToken).ConfigureAwait(false);
        return commit;
    }

    /// <summary>Merges what a run changed into the user's folder.</summary>
    /// <param name="host">The host of the run.</param>
    /// <param name="task">The sub-task.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What changed, for the orchestrator.</returns>
    internal async Task<string> CollectAsync(PeerHost host, SubTaskState task, CancellationToken cancellationToken)
    {
        var isOwn = host.Member.HostId == hostId;
        var head = await Snapshot.FindHeadAsync(root, cancellationToken).ConfigureAwait(false);
        var known = await Repository.FilterCommitsAsync(root, [task.Commit, head], cancellationToken).ConfigureAwait(false);
        var message = new WorkspaceMessage(projectId, task.RunId) { Folder = isOwn ? root : string.Empty, Known = known };
        var result = await HostCalls.MoveAsync(host.Calls, HostCall.ExportRun, message, cancellationToken).ConfigureAwait(false);
        if (result.Commit == task.Commit)
        {
            return "No files of the project changed.";
        }

        var source = isOwn ? result.Folder : files.CreateTemporaryPath();
        if (!isOwn)
        {
            await using var target = new FileStream(source, FileMode.Create, FileAccess.Write, FileShare.None);
            await HostCalls.DownloadAsync(host.Calls, result.File, target, cancellationToken).ConfigureAwait(false);
        }

        await _folder.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var name = $"{Snapshot.Prefix}{task.RunId:N}";
            _ = await Git.ReadAsync(root, ["fetch", "--quiet", "--no-tags", "--no-write-fetch-head", source, $"+{name}:{name}"], cancellationToken).ConfigureAwait(false);
            return await MergeAsync(task.Commit, result.Commit, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _folder.Release();
            if (!isOwn)
            {
                File.Delete(source);
            }
        }
    }

    /// <summary>Forgets the states of the project that a run needed.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>A task that ends when they are forgotten.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task ForgetAsync(Guid runId) => Snapshot.ForgetAsync(root, $"{runId:N}", CancellationToken.None);

    /// <summary>Finds the folder the user opened inside a repository.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="folder">The folder the user opened.</param>
    /// <returns>The relative path, which is empty for the top folder.</returns>
    private static string FindInner(string root, string folder)
    {
        var inner = Path.GetRelativePath(root, Path.GetFullPath(folder));
        return inner is "." || inner.StartsWith("..", StringComparison.Ordinal) ? string.Empty : inner;
    }

    /// <summary>Lists files in a sentence.</summary>
    /// <param name="text">The text.</param>
    /// <param name="paths">The files.</param>
    private static void AppendPaths(StringBuilder text, List<string> paths)
    {
        _ = text.AppendJoin(", ", paths.Count > MaxNamed ? paths[..MaxNamed] : paths);
        if (paths.Count > MaxNamed)
        {
            _ = text.Append(System.Globalization.CultureInfo.InvariantCulture, $" and {paths.Count - MaxNamed} more");
        }
    }

    /// <summary>Records the folder.</summary>
    /// <param name="name">The name to keep the snapshot under.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commit.</returns>
    private async Task<string> TakeAsync(string name, CancellationToken cancellationToken)
    {
        await _folder.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Snapshot.TakeAsync(root, name, string.Empty, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _folder.Release();
        }
    }

    /// <summary>Merges a state into the folder.</summary>
    /// <param name="start">The state the run started from.</param>
    /// <param name="result">The state the run left.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What changed.</returns>
    private async Task<string> MergeAsync(string start, string result, CancellationToken cancellationToken)
    {
        const string Name = "merge";
        var now = await Snapshot.TakeAsync(root, Name, string.Empty, cancellationToken).ConfigureAwait(false);
        var merge = await Git.RunAsync(root, ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", $"--merge-base={start}", now, result], cancellationToken).ConfigureAwait(false);
        var fields = merge.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (merge.Code > 1 || fields.Length == 0)
        {
            _ = merge.Require();
        }

        var changed = await Snapshot.ApplyAsync(root, now, fields[0], cancellationToken).ConfigureAwait(false);
        await Snapshot.ForgetAsync(root, Name, cancellationToken).ConfigureAwait(false);
        var text = new StringBuilder("Merged into the project: ");
        AppendPaths(text, changed.ConvertAll(static file => file.Path));
        if (fields.Length > 1)
        {
            _ = text.Append(". CONFLICTS, marked in the files: ");
            AppendPaths(text, [.. fields.AsSpan(1)]);
        }

        return text.Append('.').ToString();
    }
}
