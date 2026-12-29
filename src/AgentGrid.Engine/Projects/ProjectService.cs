// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Does what a master asks for with the project folders of this host.</summary>
/// <param name="defaultFolder">Gets the folder to start in.</param>
/// <param name="hostId">The identity that owns local turn checkpoints.</param>
/// <param name="isBusy">Whether agents or orchestration can still write to this host.</param>
internal sealed class ProjectService(Func<string> defaultFolder, Guid hostId = default, Func<bool>? isBusy = null)
{
    /// <summary>The longest text of changes to send.</summary>
    private const int MaxText = 400_000;

    /// <summary>The state of a repository without any commit.</summary>
    private const string EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    /// <summary>Includes all entries in a Git operation.</summary>
    private const string AllOption = "--all";

    /// <summary>The command that resolves repository paths and revisions.</summary>
    private const string RevisionCommand = "rev-parse";

    /// <summary>The option resolving a repository metadata path.</summary>
    private const string GitPathOption = "--git-path";

    /// <summary>Stops Git from interpreting a branch name as an option.</summary>
    private const string EndOfOptions = "--end-of-options";

    /// <summary>Combines the histories of two branches.</summary>
    private const string MergeCommand = "merge";

    /// <summary>The command that changes the branch.</summary>
    private const string SwitchCommand = "switch";

    /// <summary>The option that keeps a command silent.</summary>
    private const string Quiet = "--quiet";

    /// <summary>The option for the version of the current branch.</summary>
    private const string OurSide = "--ours";

    /// <summary>The start of the line that opens a conflict.</summary>
    private const string ConflictMark = "<<<<<<< ";

    /// <summary>Gets the current default for a command without an explicit root.</summary>
    internal string DefaultFolder => defaultFolder();

    /// <summary>Carries out a command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="permission">The most the owner of this host allows.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer, which also says what went wrong.</returns>
    internal async Task<ProjectAnswer> RunAsync(ProjectCommand command, PermissionLevel permission, CancellationToken cancellationToken)
    {
        if (permission == PermissionLevel.ReadOnly && !IsReading(command.Action))
        {
            return new() { Problem = "The owner of this host allows masters to read only." };
        }

        if (BlocksForgeWrite(command.Action))
        {
            return new() { Problem = "Wait for running work on this host to finish before changing the repository." };
        }

        var folder = Path.GetFullPath(command.Folder.Length > 0 ? command.Folder : defaultFolder());
        try
        {
            return await RunAsync(folder, command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException
            or System.Text.Json.JsonException)
        {
            return await DescribeProblemAsync(folder, exception.Message, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks whether an action leaves everything as it is.</summary>
    /// <param name="action">The action.</param>
    /// <returns>Whether it does.</returns>
    private static bool IsReading(ProjectAction action) =>
        action is ProjectAction.Read or ProjectAction.Browse or ProjectAction.ShowChanges or ProjectAction.ListPullRequests
            or (>= ProjectAction.ForgeList and <= ProjectAction.ForgeGenerate)
            or ProjectAction.SearchReferences or ProjectAction.ReadReference or ProjectAction.ListCheckpoints or ProjectAction.PreviewCheckpoint;

    /// <summary>Describes a failure together with the state it left behind.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="problem">What went wrong.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private static async Task<ProjectAnswer> DescribeProblemAsync(string folder, string problem, CancellationToken cancellationToken)
    {
        var root = Directory.Exists(folder) ? await Repository.FindRootAsync(folder, cancellationToken).ConfigureAwait(false) : string.Empty;
        var state = root.Length > 0 ? await Repository.ReadAsync(root, cancellationToken).ConfigureAwait(false) : null;
        return new() { Folder = folder, State = state, Problem = problem };
    }

    /// <summary>Lists the folders inside a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The folders. Hidden ones are left out.</returns>
    private static ProjectAnswer Browse(string folder)
    {
        var entries = new List<FolderEntry>();
        if (Path.GetDirectoryName(folder) is { } parent)
        {
            entries.Add(new("..", parent, IsRepository: false));
        }
        else
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                entries.Add(new(drive.Name, drive.Name, IsRepository: false));
            }
        }

        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var child in new DirectoryInfo(folder).EnumerateDirectories("*", options))
        {
            if (!child.Name.StartsWith('.'))
            {
                entries.Add(new(child.Name, child.FullName, Path.Exists(Path.Combine(child.FullName, ".git"))));
            }
        }

        return new() { Folder = folder, Entries = [.. entries] };
    }

    /// <summary>Clones a repository.</summary>
    /// <param name="parent">The folder to create the clone in.</param>
    /// <param name="command">The address and the name of the new folder.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The state of the clone.</returns>
    private static async Task<ProjectAnswer> CloneAsync(string parent, ProjectCommand command, CancellationToken cancellationToken)
    {
        _ = Directory.CreateDirectory(parent);
        var name = Path.GetFileName(command.Target.Length > 0 ? command.Target : Path.GetFileNameWithoutExtension(command.Name.TrimEnd('/')));
        var folder = Path.Combine(parent, name);
        _ = await Git.ReadAsync(parent, ["clone", "--", command.Name, folder], cancellationToken).ConfigureAwait(false);
        return await ReadAsync(folder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Makes a folder a repository.</summary>
    /// <param name="folder">The folder, which is created when it does not exist.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The state of the repository.</returns>
    private static async Task<ProjectAnswer> CreateAsync(string folder, CancellationToken cancellationToken)
    {
        _ = Directory.CreateDirectory(folder);
        _ = await Git.ReadAsync(folder, ["init", "--initial-branch=main"], cancellationToken).ConfigureAwait(false);
        return await ReadAsync(folder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the state of a repository.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private static async Task<ProjectAnswer> ReadAsync(string root, CancellationToken cancellationToken) =>
        new() { Folder = root, State = await Repository.ReadAsync(root, cancellationToken).ConfigureAwait(false) };

    /// <summary>Carries out a command in a repository.</summary>
    /// <param name="folder">A folder in the repository.</param>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The state afterwards.</returns>
    private static async Task<ProjectAnswer> RunInRepositoryAsync(string folder, ProjectCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return new() { Folder = folder, Problem = $"The folder {folder} does not exist on this host." };
        }

        var root = await Repository.FindRootAsync(folder, cancellationToken).ConfigureAwait(false);
        if (root.Length == 0)
        {
            return new() { Folder = folder, Problem = command.Action == ProjectAction.Read ? string.Empty : "This folder is not a Git repository." };
        }

        if (command.Action is >= ProjectAction.ForgeList and <= ProjectAction.ForgeMerge)
        {
            return await ForgeService.Default.RunAsync(root, command, cancellationToken).ConfigureAwait(false);
        }

        var text = await ChangeAsync(root, command, cancellationToken).ConfigureAwait(false);
        var requests = command.Action == ProjectAction.ListPullRequests
            ? await PullRequests.ListAsync(root, cancellationToken).ConfigureAwait(false)
            : [];
        return new() { Folder = folder, State = await Repository.ReadAsync(root, cancellationToken).ConfigureAwait(false), Text = text, PullRequests = requests };
    }

    /// <summary>Carries out the part of a command that changes something.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Text for the user.</returns>
    /// <exception cref="InvalidOperationException">A legacy review cannot be applied without inspection.</exception>
    private static async Task<string> ChangeAsync(string root, ProjectCommand command, CancellationToken cancellationToken)
    {
        switch (command.Action)
        {
            case ProjectAction.ShowChanges:
                {
                    return await ShowChangesAsync(root, command.Paths, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.Commit:
                {
                    return await CommitAsync(root, command, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.Push:
                return (await Git.PublishAsync(root, CreateArguments(command), cancellationToken).ConfigureAwait(false)).Require();
            case ProjectAction.FinishMerge:
                {
                    var path = await Git.ReadAsync(root, [RevisionCommand, GitPathOption, "MERGE_MSG"], cancellationToken).ConfigureAwait(false);
                    var message = await File.ReadAllTextAsync(Path.GetFullPath(path, root), cancellationToken).ConfigureAwait(false);
                    GitAttribution.ValidateCommit(message, await GitAccount.ResolveAsync(root, cancellationToken).ConfigureAwait(false));
                    return (await Git.PublishAsync(root, ["commit", "--no-edit"], cancellationToken).ConfigureAwait(false)).Require();
                }

            case ProjectAction.Pull:
                {
                    _ = await Git.ReadAsync(root, ["fetch", "--prune"], cancellationToken).ConfigureAwait(false);
                    return await MergeAsync(root, "@{upstream}", cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.Switch:
                {
                    return await SwitchAsync(root, command.Name, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.Merge:
                {
                    return await MergeAsync(root, command.Name, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.TakeOurs or ProjectAction.TakeTheirs or ProjectAction.MarkSolved:
                {
                    return await SolveAsync(root, command, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.Discard:
                {
                    return await DiscardAsync(root, command.Paths, cancellationToken).ConfigureAwait(false);
                }

            case ProjectAction.CreatePullRequest or ProjectAction.MergePullRequest or ProjectAction.CheckOutPullRequest:
                throw new InvalidOperationException("Open Change requests in an updated Master to inspect and confirm this action.");

            default:
                {
                    return CreateArguments(command) is { Length: > 0 } arguments
                        ? await Git.ReadAsync(root, arguments, cancellationToken).ConfigureAwait(false)
                        : string.Empty;
                }
        }
    }

    /// <summary>Chooses the arguments for an action that is a single Git command.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The arguments, which are empty when there is nothing to run.</returns>
    private static string[] CreateArguments(ProjectCommand command) => command.Action switch
    {
        ProjectAction.Fetch => ["fetch", "--prune"],
        ProjectAction.Push => ["push", "--set-upstream", "origin", "HEAD"],
        ProjectAction.CreateBranch => [SwitchCommand, "--create", command.Name, "--"],
        ProjectAction.AbortMerge => [MergeCommand, "--abort"],
        _ => [],
    };

    /// <summary>Shows how files differ from the last commit.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="paths">The files.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The differences.</returns>
    private static async Task<string> ShowChangesAsync(string root, string[] paths, CancellationToken cancellationToken)
    {
        // Even with separate indexes, concurrent snapshots can collide writing identical loose Git objects on Windows.
        var scratch = Directory.CreateTempSubdirectory("agentgrid-diff-");
        try
        {
            var locations = await Git.ReadAsync(root, [RevisionCommand, GitPathOption, "index", GitPathOption, "objects"], cancellationToken).ConfigureAwait(false);
            var files = locations.Split('\n');
            var own = Path.GetFullPath(files[0], root);
            if (File.Exists(own))
            {
                File.Copy(own, Path.Combine(scratch.FullName, "index"));
            }

            var info = scratch.CreateSubdirectory(Path.Combine("objects", "info"));
            var objects = Path.GetFullPath(files[1], root).Replace(Path.DirectorySeparatorChar, '/');
            await File.WriteAllTextAsync(Path.Combine(info.FullName, "alternates"), $"{objects}\n", cancellationToken).ConfigureAwait(false);
            _ = await Git.CompareAsync(root, scratch, ["-c", "core.safecrlf=false", "add", AllOption, "--", "."], cancellationToken).ConfigureAwait(false);
            string[] selected = [.. Array.ConvertAll(paths, static path => $":(literal){path}")];
            var text = await Git.CompareAsync(root, scratch, ["diff", "--cached", "--no-color", "--no-ext-diff", "--", .. selected], cancellationToken).ConfigureAwait(false);
            return text.Length > MaxText ? $"{text.AsSpan(0, MaxText)}\n(The rest is too long to show.)" : text;
        }
        finally
        {
            Workspaces.DeleteFolder(scratch);
        }
    }

    /// <summary>Commits files.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="command">The files and the message.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the command wrote.</returns>
    /// <exception cref="InvalidOperationException">There is nothing to commit or no message.</exception>
    private static async Task<string> CommitAsync(string root, ProjectCommand command, CancellationToken cancellationToken)
    {
        GitAttribution.ValidateCommit(command.Text, await GitAccount.ResolveAsync(root, cancellationToken).ConfigureAwait(false));
        if (command.Paths.Length == 0 || string.IsNullOrWhiteSpace(command.Text))
        {
            throw new InvalidOperationException("Choose files and write a message first.");
        }

        using var paths = new PathList(command.Paths);
        _ = await Git.ReadAsync(root, ["add", AllOption, .. paths.Arguments], cancellationToken).ConfigureAwait(false);
        return (await Git.PublishAsync(root, ["commit", "--only", "-m", command.Text, .. paths.Arguments], cancellationToken).ConfigureAwait(false)).Require();
    }

    /// <summary>Switches to a branch. A remote branch gets a local one that follows it.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the command wrote.</returns>
    private static async Task<string> SwitchAsync(string root, string branch, CancellationToken cancellationToken)
    {
        var isLocal = (await Git.RunAsync(root, ["show-ref", "--verify", Quiet, $"refs/heads/{branch}"], cancellationToken).ConfigureAwait(false)).IsSuccess;
        string[] arguments = isLocal ? [SwitchCommand, branch, "--"] : [SwitchCommand, "--track", branch, "--"];
        return branch.StartsWith('-') ? string.Empty : await Git.ReadAsync(root, arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Merges a branch. Conflicts are no failure, because the state shows them.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the command wrote.</returns>
    private static async Task<string> MergeAsync(string root, string branch, CancellationToken cancellationToken)
    {
        // A fast-forward only moves a ref. Enforce that again in Git if either ref changes after this check.
        var forward = await Git.RunAsync(root, ["merge-base", "--is-ancestor", EndOfOptions, "HEAD", branch], cancellationToken).ConfigureAwait(false);
        if (forward.IsSuccess)
        {
            return await Git.ReadAsync(root, [MergeCommand, "--ff-only", EndOfOptions, branch], cancellationToken).ConfigureAwait(false);
        }

        var message = $"Merge {branch}";
        GitAttribution.Validate(message);
        var result = await Git.PublishAsync(root, [MergeCommand, "--no-edit", "-m", message, EndOfOptions, branch], cancellationToken).ConfigureAwait(false);
        var isOpen = (await Git.RunAsync(root, [RevisionCommand, "--verify", Quiet, "MERGE_HEAD"], cancellationToken).ConfigureAwait(false)).IsSuccess;
        return isOpen ? result.Output : result.Require();
    }

    /// <summary>Solves conflicts.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="command">The files and how to solve them.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>An empty string.</returns>
    private static async Task<string> SolveAsync(string root, ProjectCommand command, CancellationToken cancellationToken)
    {
        foreach (var path in command.Paths)
        {
            if (command.Action == ProjectAction.MarkSolved)
            {
                await RequireSolvedAsync(root, path, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await TakeSideAsync(root, path, command.Action == ProjectAction.TakeOurs ? OurSide : "--theirs", cancellationToken).ConfigureAwait(false);
            }
        }

        using var paths = new PathList(command.Paths);
        return await Git.ReadAsync(root, ["add", AllOption, .. paths.Arguments], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Takes one version of a file with a conflict.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="path">The file.</param>
    /// <param name="side">The option for the version.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the file has the version.</returns>
    /// <exception cref="InvalidOperationException">The file has no conflict.</exception>
    private static async Task TakeSideAsync(string root, string path, string side, CancellationToken cancellationToken)
    {
        // Each line describes one version: mode, content and number, then a tab and the path.
        var file = $":(literal){path}";
        var versions = await Git.ReadAsync(root, ["ls-files", "--unmerged", "-z", "--", file], cancellationToken).ConfigureAwait(false);
        if (versions.Length == 0)
        {
            throw new InvalidOperationException($"{path} has no conflict.");
        }

        if (versions.Contains(side == OurSide ? " 2\t" : " 3\t", StringComparison.Ordinal))
        {
            _ = await Git.ReadAsync(root, ["checkout", side, "--", file], cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // That side deleted the file.
            File.Delete(Path.Combine(root, path));
        }
    }

    /// <summary>Requires that a file contains no conflict any more.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the file is checked.</returns>
    /// <exception cref="InvalidOperationException">There is a conflict in the file.</exception>
    private static async Task RequireSolvedAsync(string root, string path, CancellationToken cancellationToken)
    {
        var file = Path.Combine(root, path);
        if (!File.Exists(file))
        {
            return;
        }

        await foreach (var line in File.ReadLinesAsync(file, cancellationToken).ConfigureAwait(false))
        {
            if (line.StartsWith(ConflictMark, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"{path} still contains a conflict.");
            }
        }
    }

    /// <summary>Undoes changes. The changes are kept in the repository under a name with the time.</summary>
    /// <param name="root">The top folder.</param>
    /// <param name="paths">The files.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Where the changes are kept.</returns>
    private static async Task<string> DiscardAsync(string root, string[] paths, CancellationToken cancellationToken)
    {
        var name = $"discarded/{TimeProvider.System.GetUtcNow():yyyyMMdd-HHmmss}";
        var now = await Snapshot.TakeAsync(root, name, string.Empty, cancellationToken).ConfigureAwait(false);
        var head = await Snapshot.FindHeadAsync(root, cancellationToken).ConfigureAwait(false);
        var restored = new List<string>();
        foreach (var file in await Snapshot.CompareAsync(root, head.Length > 0 ? head : EmptyTree, now, cancellationToken).ConfigureAwait(false))
        {
            if (!paths.Contains(file.Path))
            {
                continue;
            }

            if (file.Kind == ChangeKind.Added)
            {
                _ = await Git.RunAsync(root, ["rm", "--cached", "--force", Quiet, "--ignore-unmatch", "--", $":(literal){file.Path}"], cancellationToken).ConfigureAwait(false);
                File.Delete(Path.Combine(root, file.Path));
            }
            else
            {
                restored.Add(file.Path);
            }
        }

        if (restored.Count > 0)
        {
            using var list = new PathList(restored);
            _ = await Git.ReadAsync(root, ["restore", "--source=HEAD", "--staged", "--worktree", .. list.Arguments], cancellationToken).ConfigureAwait(false);
        }

        return $"The changes are kept in {Snapshot.Prefix}{name}.";
    }

    /// <summary>Checks whether a write races active node work.</summary>
    /// <param name="action">Selected action.</param>
    /// <returns>Whether to wait.</returns>
    private bool BlocksForgeWrite(ProjectAction action) => action is >= ProjectAction.ForgePublish and <= ProjectAction.ForgeMerge && isBusy?.Invoke() == true;

    /// <summary>Carries out a command that is allowed.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The answer.</returns>
    private async Task<ProjectAnswer> RunAsync(string folder, ProjectCommand command, CancellationToken cancellationToken) => command.Action switch
    {
        ProjectAction.ListCheckpoints or ProjectAction.PreviewCheckpoint or ProjectAction.RestoreCheckpoint => await RunCheckpointAsync(folder, command, cancellationToken).ConfigureAwait(false),
        ProjectAction.Browse => Browse(folder),
        ProjectAction.ApplyCandidate when isBusy?.Invoke() == true => new() { Problem = "Wait for tasks on this host to finish before applying a candidate." },
        ProjectAction.PrepareComparison => await CandidateReview.PrepareAsync(folder, cancellationToken).ConfigureAwait(false),
        ProjectAction.CreateCandidate or ProjectAction.PreviewCandidate or ProjectAction.ApplyCandidate or ProjectAction.CreateWorktree or ProjectAction.RemoveWorktree =>
            await BranchWorktrees.RunAsync(folder, command, cancellationToken).ConfigureAwait(false),
        ProjectAction.SearchReferences => await ReferenceFiles.SearchAsync(folder, command.Text, cancellationToken).ConfigureAwait(false),
        ProjectAction.ReadReference => await ReferenceFiles.ReadAsync(folder, command.Name, cancellationToken).ConfigureAwait(false),
        ProjectAction.Clone => await CloneAsync(folder, command, cancellationToken).ConfigureAwait(false),
        ProjectAction.Create => await CreateAsync(folder, cancellationToken).ConfigureAwait(false),
        _ => await RunInRepositoryAsync(folder, command, cancellationToken).ConfigureAwait(false),
    };

    /// <summary>Reviews or restores a locally retained task turn.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="command">The selection.</param>
    /// <param name="token">Stops the operation.</param>
    /// <returns>The reviewed turn.</returns>
    private async Task<ProjectAnswer> RunCheckpointAsync(string folder, ProjectCommand command, CancellationToken token)
    {
        if (command.Action == ProjectAction.RestoreCheckpoint && isBusy?.Invoke() == true)
        {
            return new() { Problem = "Stop all tasks on this host before restoring turn files." };
        }

        var root = await Repository.FindRootAsync(folder, token).ConfigureAwait(false);
        if (root.Length == 0 || !Guid.TryParse(command.Name, out var id))
        {
            return new() { Problem = "A repository and a valid checkpoint or task identifier are required." };
        }

        if (command.Action == ProjectAction.ListCheckpoints)
        {
            return new() { Folder = root, Checkpoints = await TurnCheckpoints.ListAsync(root, id, token, hostId).ConfigureAwait(false) };
        }

        var turn = await TurnCheckpoints.RestoreAsync(root, id, command.Paths, command.Action == ProjectAction.RestoreCheckpoint, token, hostId).ConfigureAwait(false);
        return new()
        {
            Folder = root,
            Checkpoints = [turn],
            Text = "External side effects, commits, the Git index, ignored files and provider sessions are excluded. The original conversation is retained.",
        };
    }
}
