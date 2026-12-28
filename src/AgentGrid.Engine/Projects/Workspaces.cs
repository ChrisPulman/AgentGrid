// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>
/// Gives each sub-task its own copy of a project. The copies come from repositories that this host keeps for the grid.
/// The user's own folders are never touched.
/// </summary>
/// <param name="projectsFolder">The folder for the repositories.</param>
/// <param name="workFolder">The folder for the copies.</param>
/// <param name="files">The files that travel between hosts.</param>
internal sealed class Workspaces(string projectsFolder, string workFolder, FileStore files) : IAsyncDisposable
{
    /// <summary>The names under which the start of each run is kept.</summary>
    private const string StartPrefix = "refs/agentgrid-start/";

    /// <summary>The name that keeps the last state, so that only changes have to be sent the next time.</summary>
    private const string LastState = "refs/agentgrid-last/state";

    /// <summary>The name that keeps the commit the last state is based on.</summary>
    private const string LastBase = "refs/agentgrid-last/base";

    /// <summary>The command that manages copies.</summary>
    private const string WorktreeCommand = "worktree";

    /// <summary>The command that gives a commit a name.</summary>
    private const string UpdateCommand = "update-ref";

    /// <summary>The option that keeps a command silent.</summary>
    private const string Quiet = "--quiet";

    /// <summary>The settings of a new repository. A program that watches a copy would keep it from being deleted.</summary>
    private const string Settings = "[core]\n\tlongpaths = true\n\tfsmonitor = false\n";

    /// <summary>The file with the settings of a repository.</summary>
    private const string SettingsFile = "config";

    /// <summary>Finds the files of a folder, but not those behind links, which can belong to the user.</summary>
    private static readonly EnumerationOptions _own = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    /// <summary>Lets one command change the repositories at a time.</summary>
    private readonly SemaphoreSlim _changing = new(1, 1);

    /// <summary>Protects the removals.</summary>
    private readonly Lock _gate = new();

    /// <summary>Ends when all copies that are no longer needed are gone.</summary>
    private Task _removals = Task.CompletedTask;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Task removals;
        lock (_gate)
        {
            removals = _removals;
        }

        await removals.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _changing.Dispose();
    }

    /// <summary>Packs a snapshot into a file.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="name">The name of the snapshot.</param>
    /// <param name="known">The commits that the receiver has.</param>
    /// <param name="files">Receives the file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The hash of the file.</returns>
    internal static async Task<string> PackAsync(string repository, string name, string[] known, FileStore files, CancellationToken cancellationToken)
    {
        var path = files.CreateTemporaryPath();
        string[] without = known.Length > 0 ? ["--not", .. known] : [];
        _ = await Git.ReadAsync(repository, ["bundle", "create", Quiet, path, Snapshot.Prefix + name, .. without], cancellationToken).ConfigureAwait(false);
        return await files.AddAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes a folder. Git marks its files as read-only, which would stop a plain delete on Windows.</summary>
    /// <param name="folder">The folder.</param>
    internal static void DeleteFolder(DirectoryInfo folder)
    {
        foreach (var file in folder.EnumerateFiles("*", _own))
        {
            try
            {
                file.Attributes = FileAttributes.Normal;
            }
            catch (FileNotFoundException)
            {
                // Git tidies up in the background and may have deleted one of its files since they were listed.
                continue;
            }
        }

        const int sharingViolation = unchecked((int)0x80070020);
        const int attempts = 40;
        const int intervalMilliseconds = 50;
        for (var attempt = 1; attempt < attempts; attempt++)
        {
            try
            {
                folder.Delete(recursive: true);
                return;
            }
            catch (IOException error) when (OperatingSystem.IsWindows() && error.HResult == sharingViolation)
            {
                // A terminated process can still have a pending close on its working directory.
                Thread.Sleep(intervalMilliseconds);
            }
        }

        folder.Delete(recursive: true);
    }

    /// <summary>Lists the states of a project that this host has.</summary>
    /// <param name="message">The project.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commits.</returns>
    internal async Task<WorkspaceMessage> ListAsync(WorkspaceMessage message, CancellationToken cancellationToken)
    {
        // The folder is there before the repository is complete, so this waits until that is done.
        var repository = GetRepository(message.ProjectId);
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await IsCompleteAsync(repository, cancellationToken).ConfigureAwait(false))
            {
                return message;
            }

            var commits = await Git.ReadAsync(repository, ["for-each-ref", "--sort=-creatordate", "--count=50", "--format=%(objectname)"], cancellationToken).ConfigureAwait(false);
            return message with { Known = commits.Split('\n', StringSplitOptions.RemoveEmptyEntries) };
        }
        finally
        {
            _ = _changing.Release();
        }
    }

    /// <summary>Takes a state of a project over.</summary>
    /// <param name="message">The project, the task and where the state is.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The same message.</returns>
    internal async Task<WorkspaceMessage> ImportAsync(WorkspaceMessage message, CancellationToken cancellationToken)
    {
        var repository = GetRepository(message.ProjectId);
        var source = message.File.Length > 0 ? files.GetPath(message.File) : message.Folder;
        var name = $"{Snapshot.Prefix}{message.Id:N}";
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await IsCompleteAsync(repository, cancellationToken).ConfigureAwait(false))
            {
                // Git also completes a repository that it could not finish, because the host was stopped.
                PrivateFile.CreateFolder(projectsFolder);
                _ = await Git.ReadAsync(projectsFolder, ["init", "--bare", Quiet, repository], cancellationToken).ConfigureAwait(false);
                await File.AppendAllTextAsync(Path.Combine(repository, SettingsFile), Settings, cancellationToken).ConfigureAwait(false);
            }

            if (message.File.Length + message.Folder.Length > 0)
            {
                string[] arguments = ["fetch", Quiet, "--no-tags", "--no-write-fetch-head", source, $"+{name}:{name}", $"+{name}:{LastState}"];
                _ = await Git.ReadAsync(repository, arguments, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _ = await Git.ReadAsync(repository, [UpdateCommand, name, message.Commit], cancellationToken).ConfigureAwait(false);
                _ = await Git.ReadAsync(repository, [UpdateCommand, LastState, name], cancellationToken).ConfigureAwait(false);
            }

            _ = await Git.RunAsync(repository, [UpdateCommand, LastBase, $"{name}^"], cancellationToken).ConfigureAwait(false);
            if (message.Remote.Length > 0)
            {
                _ = await Git.ReadAsync(repository, [SettingsFile, "remote.origin.url", message.Remote], cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = _changing.Release();
        }

        if (message.File.Length > 0)
        {
            files.Delete(message.File);
        }

        return message;
    }

    /// <summary>Creates the copy for a run.</summary>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The folder the agent works in.</returns>
    internal async Task<string> CheckOutAsync(RunRequest request, CancellationToken cancellationToken)
    {
        var folder = GetFolder(request.RunId);
        var repository = GetRepository(request.ProjectId);
        PrivateFile.CreateFolder(workFolder);
        await _changing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _ = await Git.ReadAsync(repository, [WorktreeCommand, "add", Quiet, "--detach", folder, request.Commit], cancellationToken).ConfigureAwait(false);
            _ = await Git.ReadAsync(repository, [UpdateCommand, $"{StartPrefix}{request.RunId:N}", request.Commit], cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _changing.Release();
        }

        // The user may have opened a folder inside the repository.
        var inner = Path.GetFullPath(Path.Combine(folder, request.WorkingDirectory));
        return inner.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Directory.Exists(inner) ? inner : folder;
    }

    /// <summary>Records what a run changed.</summary>
    /// <param name="message">The project and the run. Its folder is set when the caller is on this host.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The new state and where to get it. The state is unchanged when the run changed nothing.</returns>
    internal async Task<WorkspaceMessage> ExportAsync(WorkspaceMessage message, CancellationToken cancellationToken)
    {
        var repository = GetRepository(message.ProjectId);
        var folder = GetFolder(message.Id);
        var name = message.Id.ToString("N");
        var start = await Git.ReadAsync(repository, ["rev-parse", "--verify", StartPrefix + name], cancellationToken).ConfigureAwait(false);
        var commit = await Snapshot.TakeAsync(folder, name, start, cancellationToken).ConfigureAwait(false);
        var changes = await Snapshot.CompareAsync(repository, start, commit, cancellationToken).ConfigureAwait(false);
        if (changes.Count == 0)
        {
            return message with { Commit = start };
        }

        if (message.Folder.Length > 0)
        {
            return message with { Commit = commit, Folder = repository };
        }

        var known = await Repository.FilterCommitsAsync(repository, message.Known, cancellationToken).ConfigureAwait(false);
        var file = await PackAsync(repository, name, known, files, cancellationToken).ConfigureAwait(false);
        return message with { Commit = commit, File = file };
    }

    /// <summary>Deletes the copy of a run in the background.</summary>
    /// <param name="request">The run.</param>
    internal void Release(RunRequest request)
    {
        lock (_gate)
        {
            _removals = RemoveAsync(_removals, request);
        }
    }

    /// <summary>Deletes the copies of runs that were lost when the host stopped.</summary>
    /// <param name="startedAt">When the host started. Newer copies are in use.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when they are gone.</returns>
    internal async Task CleanUpAsync(DateTime startedAt, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(workFolder) || !Directory.Exists(projectsFolder))
        {
            return;
        }

        foreach (var copy in new DirectoryInfo(workFolder).EnumerateDirectories())
        {
            if (copy.CreationTimeUtc < startedAt)
            {
                TryDelete(copy);
            }
        }

        foreach (var repository in Directory.EnumerateDirectories(projectsFolder))
        {
            _ = await Git.RunAsync(repository, [WorktreeCommand, "prune"], cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks whether a repository is complete. Its settings are written last.</summary>
    /// <param name="repository">The repository.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Whether it is.</returns>
    private static async Task<bool> IsCompleteAsync(string repository, CancellationToken cancellationToken)
    {
        var path = Path.Combine(repository, SettingsFile);
        return File.Exists(path) && (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Contains(Settings, StringComparison.Ordinal);
    }

    /// <summary>Deletes a copy unless a program still uses it. The next start of the host tries that again.</summary>
    /// <param name="copy">The copy.</param>
    private static void TryDelete(DirectoryInfo copy)
    {
        try
        {
            DeleteFolder(copy);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Gets the repository that this host keeps for a project.</summary>
    /// <param name="projectId">The project.</param>
    /// <returns>The path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string GetRepository(Guid projectId) => Path.Combine(projectsFolder, $"{projectId:N}.git");

    /// <summary>Gets the folder for the copy of a run.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>The path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string GetFolder(Guid runId) => Path.Combine(Path.GetFullPath(workFolder), runId.ToString("N"));

    /// <summary>Deletes the copy of a run.</summary>
    /// <param name="before">The removals that go first.</param>
    /// <param name="request">The run.</param>
    /// <returns>A task that ends when it is gone.</returns>
    private async Task RemoveAsync(Task before, RunRequest request)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        var repository = GetRepository(request.ProjectId);
        if (request.ProjectId == Guid.Empty || !Directory.Exists(repository))
        {
            return;
        }

        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            var name = request.RunId.ToString("N");
            _ = await Git.RunAsync(repository, [WorktreeCommand, "remove", "--force", GetFolder(request.RunId)], CancellationToken.None).ConfigureAwait(false);
            await Snapshot.ForgetAsync(repository, name, CancellationToken.None).ConfigureAwait(false);
            _ = await Git.RunAsync(repository, [UpdateCommand, "-d", StartPrefix + name], CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _ = _changing.Release();
        }
    }
}
