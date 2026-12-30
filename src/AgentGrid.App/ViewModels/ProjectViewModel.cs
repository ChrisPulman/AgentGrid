// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a project folder on a host and works with its repository.</summary>
/// <param name="info">The project.</param>
/// <param name="owner">Gives access to the hosts.</param>
/// <param name="save">Keeps changes to the project.</param>
internal sealed class ProjectViewModel(ProjectInfo info, IProjectOwner owner, Action save) : ViewModel
{
    /// <summary>The name for work without a project.</summary>
    public const string NoneName = "No project";

    /// <summary>The timeout for a workspace diff read.</summary>
    private const int WorkspaceDiffTimeoutSeconds = 15;

    /// <summary>The state of the repository.</summary>
    private RepositoryState? _state;

    /// <summary>Whether values come from the host and not from the user.</summary>
    private bool _isShowing;

    /// <summary>The commands that the host carries out.</summary>
    private int _commands;

    /// <summary>The number of the last question about the state.</summary>
    private int _asked;

    /// <summary>The number of the question whose answer is shown.</summary>
    private int _shown;

    /// <summary>The number of the last question about the changes of a file.</summary>
    private int _compared;

    /// <summary>Gets the ways to merge a pull request.</summary>
    public static string[] MergeMethods { get; } = ["merge", "squash", "rebase"];

    /// <summary>Gets session review drafts and their confirmation boundary.</summary>
    public ReviewCommentsViewModel Review => field ??= new(
        () => (owner as MainViewModel)?.ReviewTarget(this),
        (task, prompt) => owner is MainViewModel main ? main.SendReviewAsync(this, task, prompt) : Task.FromResult(false));

    /// <summary>Gets what is known about the project.</summary>
    public ProjectInfo Info { get; private set; } = info;

    /// <summary>Gets or sets whether to show provider-native subagents for tasks in this project.</summary>
    public bool ShowSubagents
    {
        get => IsNone || NotebookOwner?.ShowsSubagents(Info.Id) != false;
        set
        {
            if (IsNone || value == ShowSubagents || NotebookOwner is not { } main)
            {
                return;
            }

            main.Change(settings => settings with
            {
                HiddenSubagentProjects = value
                    ? Array.FindAll(settings.HiddenSubagentProjects, id => id != Info.Id)
                    : [.. settings.HiddenSubagentProjects, Info.Id],
            });
            Raise(nameof(ShowSubagents));
        }
    }

    /// <summary>Gets a value indicating whether this stands for work without a project.</summary>
    public bool IsNone => Info.Id == Guid.Empty;

    /// <summary>Gets the name.</summary>
    public string Name => IsNone ? NoneName : Info.Name;

    /// <summary>Gets the folders of the project on hosts that are known.</summary>
    public ObservableCollection<PlaceViewModel> Places { get; } = [];

    /// <summary>Gets or sets the folder that is shown.</summary>
    public PlaceViewModel? Place
    {
        get;
        set
        {
            if (Set(ref field, value) && value is not null && !_isShowing)
            {
                _ = RefreshAsync();
            }
        }
    }

    /// <summary>Gets the hosts that could get the project too.</summary>
    public ObservableCollection<HostViewModel> Others { get; } = [];

    /// <summary>Gets a value indicating whether another host could get the project.</summary>
    public bool HasOthers => Others.Count > 0 && Info.Remote.Length > 0;

    /// <summary>Gets a value indicating whether the folder is a repository.</summary>
    public bool IsRepository => _state is not null;

    /// <summary>Gets a value indicating whether the folder is known not to be a repository.</summary>
    public bool IsPlainFolder
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets the branches.</summary>
    public string[] Branches => _state?.Branches ?? [];

    /// <summary>Gets or sets the current branch. Setting it switches the folder to another one.</summary>
    public string? Branch
    {
        get;
        set
        {
            if (Set(ref field, value) && value is not null && !_isShowing)
            {
                _ = RunAsync(new(ProjectAction.Switch, string.Empty) { Name = value });
            }
        }
    }

    /// <summary>Gets or sets the name for a new branch.</summary>
    public string NewBranch
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Gets or sets the branch to merge into the current one.</summary>
    public string? MergeSource
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value);
    }

    /// <summary>Gets the text of the button that gets commits.</summary>
    public string PullText => _state is { Behind: > 0 } state ? $"Pull {state.Behind}" : "Pull";

    /// <summary>Gets the text of the button that sends commits.</summary>
    public string PushText => _state is { Ahead: > 0 } state ? $"Push {state.Ahead}" : "Push";

    /// <summary>Gets a value indicating whether there is a remote.</summary>
    public bool HasRemote => _state?.Remote.Length > 0;

    /// <summary>Gets whether the current remote supports hosted management.</summary>
    public bool HasRepositoryWorkspace => _state?.Remote is { Length: > 0 } remote && Services.Repositories.RepositoryPages.FromRemote(remote) is not null;

    /// <summary>Gets a value indicating whether a merge is not finished.</summary>
    public bool IsMerging => _state?.Merging.Length > 0;

    /// <summary>Gets what an unfinished merge waits for.</summary>
    public string MergeText
    {
        get
        {
            var conflicts = ListConflicts().Count;
            return conflicts == 0
                ? $"Every conflict with {_state?.Merging} is solved. Finish the merge to commit it."
                : $"{conflicts} file{(conflicts == 1 ? " conflicts" : "s conflict")} with {_state?.Merging}.";
        }
    }

    /// <summary>Gets a value indicating whether files still have conflicts.</summary>
    public bool HasConflicts => ListConflicts().Count > 0;

    /// <summary>Gets the changed files.</summary>
    public ObservableCollection<ChangeViewModel> Changes { get; } = [];

    /// <summary>Gets the title of the list of changed files.</summary>
    public string ChangesTitle => Changes.Count == 0 ? "No changes" : $"{Changes.Count} changed file{(Changes.Count == 1 ? string.Empty : "s")}";

    /// <summary>Gets a value indicating whether there are changed files.</summary>
    public bool HasChanges => Changes.Count > 0;

    /// <summary>Gets a value indicating whether there is something to commit. An unfinished merge has its own button for that.</summary>
    public bool CanCommit => HasChanges && !IsMerging;

    /// <summary>Gets or sets the file whose changes are shown.</summary>
    public ChangeViewModel? Change
    {
        get;
        set
        {
            if (!Set(ref field, value) || _isShowing)
            {
                return;
            }

            Raise(nameof(IsComparing));
            Review.CloseFile();
            Comparison = [];
            _ = value is null ? Task.CompletedTask : CompareAsync(value);
        }
    }

    /// <summary>Gets a value indicating whether the changes of a file are shown.</summary>
    public bool IsComparing => Change is not null;

    /// <summary>Gets what to say while there is nothing to show, or an empty string.</summary>
    public string ComparisonText
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the changes of the file.</summary>
    public DiffLine[] Comparison
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = [];

    /// <summary>Gets or sets the message for the next commit.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => Set(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Gets a value indicating whether an agent writes the message.</summary>
    public bool IsWriting
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(WriteText));
            }
        }
    }

    /// <summary>Gets the text of the button that writes the message.</summary>
    public string WriteText => IsWriting ? "Writing…" : "Write message";

    /// <summary>Gets a value indicating whether the host is at work.</summary>
    public bool IsBusy
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets what went wrong.</summary>
    public string Problem
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the result of the last command.</summary>
    public string Note
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the Master responsible for execution consent.</summary>
    internal MainViewModel? NotebookOwner => owner as MainViewModel;

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => Name;

    /// <summary>Shows the project with its hosts.</summary>
    /// <returns>A task that ends when the state is shown.</returns>
    internal Task OpenAsync()
    {
        _isShowing = true;
        var hostId = Place?.HostId;
        Places.Clear();
        Others.Clear();
        foreach (var host in owner.Hosts)
        {
            var folder = Info.FindFolder(host.Saved.Id);
            if (folder.Length > 0)
            {
                Places.Add(new(host.Saved.Id, host.Name, folder));
            }
            else if (host.IsOnline)
            {
                Others.Add(host);
            }
        }

        Place = Find(hostId);
        Raise(nameof(HasOthers));
        _isShowing = false;
        return Place is null ? Task.CompletedTask : RefreshAsync();
    }

    /// <summary>Notes that a further host has the project.</summary>
    /// <param name="folder">The host and the folder.</param>
    internal void AddFolder(ProjectFolder folder)
    {
        Info = Info.WithFolder(folder.HostId, folder.Path);
        save();
    }

    /// <summary>Reads the state.</summary>
    /// <returns>A task that ends when it is shown.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => IsNone || IsBusy ? Task.CompletedTask : RunAsync(new(ProjectAction.Read, string.Empty));

    /// <summary>Makes the folder a repository.</summary>
    /// <returns>A task that ends when it is one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CreateRepositoryAsync() => RunAsync(new(ProjectAction.Create, string.Empty));

    /// <summary>Asks the remote for new commits.</summary>
    /// <returns>A task that ends when they are here.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FetchAsync() => RunAsync(new(ProjectAction.Fetch, string.Empty));

    /// <summary>Merges new commits of the remote.</summary>
    /// <returns>A task that ends when they are merged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PullAsync() => RunAsync(new(ProjectAction.Pull, string.Empty));

    /// <summary>Sends commits to the remote.</summary>
    /// <returns>A task that ends when they are there.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PushAsync() => RunAsync(new(ProjectAction.Push, string.Empty));

    /// <summary>Creates a branch and switches to it.</summary>
    /// <returns>A task that ends when it is the current one.</returns>
    internal async Task CreateBranchAsync()
    {
        if (await RunAsync(new(ProjectAction.CreateBranch, string.Empty) { Name = NewBranch.Trim() }))
        {
            NewBranch = string.Empty;
        }
    }

    /// <summary>Merges a branch into the current one.</summary>
    /// <returns>A task that ends when it is merged or has conflicts.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MergeAsync() => MergeSource is null ? Task.CompletedTask : RunAsync(new(ProjectAction.Merge, string.Empty) { Name = MergeSource });

    /// <summary>Commits an unfinished merge.</summary>
    /// <returns>A task that ends when it is committed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FinishMergeAsync() => RunAsync(new(ProjectAction.FinishMerge, string.Empty));

    /// <summary>Gives an unfinished merge up.</summary>
    /// <returns>A task that ends when the folder is as before.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AbortMergeAsync() => RunAsync(new(ProjectAction.AbortMerge, string.Empty));

    /// <summary>Solves a conflict with the version of the current branch.</summary>
    /// <param name="change">The file.</param>
    /// <returns>A task that ends when it is solved.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TakeOursAsync(ChangeViewModel change) => RunAsync(new(ProjectAction.TakeOurs, string.Empty) { Paths = [change.Path] });

    /// <summary>Solves a conflict with the version of the other branch.</summary>
    /// <param name="change">The file.</param>
    /// <returns>A task that ends when it is solved.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TakeTheirsAsync(ChangeViewModel change) => RunAsync(new(ProjectAction.TakeTheirs, string.Empty) { Paths = [change.Path] });

    /// <summary>Notes that someone solved a conflict in the file.</summary>
    /// <param name="change">The file.</param>
    /// <returns>A task that ends when it is noted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MarkSolvedAsync(ChangeViewModel change) => RunAsync(new(ProjectAction.MarkSolved, string.Empty) { Paths = [change.Path] });

    /// <summary>Gives the conflicts to the grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SolveWithGrid() => owner.Ask(
        $"""
        A merge of {_state?.Merging} into {_state?.Branch} has conflicts in these files:
        {string.Join('\n', ListConflicts())}

        Solve every conflict so that the intent of both sides is kept, and remove the conflict markers.
        Build and test the project if it has a build. Do not commit. Tell me what you decided for each file.
        """);

    /// <summary>Lists the files for the next commit.</summary>
    /// <returns>The files.</returns>
    internal List<ChangeViewModel> ListChosenChanges()
    {
        var files = new List<ChangeViewModel>(Changes.Count);
        foreach (var change in Changes)
        {
            if (change.IsChosen)
            {
                files.Add(change);
            }
        }

        return files;
    }

    /// <summary>Writes the message for the next commit from the chosen files and their changes.</summary>
    /// <returns>A task that ends when the message is there.</returns>
    internal async Task WriteMessageAsync()
    {
        var files = ListChosenChanges();
        if (IsWriting || Place is not { } place || owner.FindHost(place.HostId) is not { } host)
        {
            return;
        }

        if (files.Count == 0)
        {
            Problem = "Tick the files for the commit first.";
            return;
        }

        (IsWriting, Problem, Note) = (true, string.Empty, string.Empty);
        var before = Message;
        try
        {
            var (answer, _) = await CallAsync(host, new(ProjectAction.ShowChanges, place.Path) { Paths = [.. files.ConvertAll(static file => file.Path)] });
            var text = CommitDraft.Read(await owner.AskAgentAsync(place.HostId, place.Path, CommitDraft.Ask(files, answer?.Text ?? string.Empty)));
            Note = text.Length > 0 ? string.Empty : $"No agent of {host.Name} could write a message now, so this one only names the files.";

            // What the user wrote in the meantime counts more.
            text = text.Length > 0 ? text : CommitDraft.Write(files);
            Message = Message == before ? text : Message;
        }
        finally
        {
            IsWriting = false;
        }
    }

    /// <summary>Commits the chosen files.</summary>
    /// <returns>Whether it worked.</returns>
    internal async Task<bool> CommitAsync()
    {
        if (!await RunAsync(new(ProjectAction.Commit, string.Empty) { Text = Message.Trim(), Paths = ListChosen() }))
        {
            return false;
        }

        Message = string.Empty;
        return true;
    }

    /// <summary>Commits the chosen files and sends the commit to the remote.</summary>
    /// <returns>A task that ends when it is there.</returns>
    internal async Task CommitAndPushAsync()
    {
        if (await CommitAsync())
        {
            await PushAsync();
        }
    }

    /// <summary>Undoes the changes of the chosen files. The host keeps a copy.</summary>
    /// <returns>A task that ends when they are undone.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DiscardAsync() => RunAsync(new(ProjectAction.Discard, string.Empty) { Paths = ListChosen() });

    /// <summary>Closes the comparison.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CloseComparison() => Change = null;

    /// <summary>Runs a forge operation only on the originally selected node and checkout.</summary>
    /// <param name="place">Pinned location.</param>
    /// <param name="command">Review or confirmed write.</param>
    /// <returns>The node response.</returns>
    /// <exception cref="IOException">The location changed or the host could not complete the request.</exception>
    internal async Task<ProjectAnswer> ForgeAsync(PlaceViewModel place, ProjectCommand command)
    {
        if (Place != place || owner.FindHost(place.HostId) is not { IsOnline: true } host || IsBusy)
        {
            throw new IOException("Wait for the selected project and node to be available.");
        }

        var answer = await AskAsync(host, command with { Folder = place.Path });
        if (answer is null || answer.Problem.Length != 0)
        {
            throw new IOException(Problem);
        }

        if (Place != place || answer.Forge is null)
        {
            throw new IOException("The project changed or the selected node needs an update. Refresh before continuing.");
        }

        return answer;
    }

    /// <summary>Clones the project on another host, so that it can lead there too.</summary>
    /// <param name="host">The host.</param>
    /// <returns>A task that ends when the project is there.</returns>
    internal async Task CloneToAsync(HostViewModel host)
    {
        var command = new ProjectCommand(ProjectAction.Clone, string.Empty) { Name = Info.Remote, Target = Info.Name };
        if (await AskAsync(host, command) is not { Problem.Length: 0 } answer)
        {
            return;
        }

        AddFolder(new(host.Saved.Id, answer.Folder));
        await OpenAsync();
    }

    /// <summary>Creates terminal controls pinned to the current project location.</summary>
    /// <param name="draft">Adds reviewed output to the prompt draft.</param>
    /// <returns>The terminal context, or null when no online project location is selected.</returns>
    internal TerminalViewModel? CreateTerminal(Action<string> draft)
    {
        if (Place is not { } place || owner.FindHost(place.HostId) is not { IsOnline: true } host)
        {
            Problem = "Choose a project folder on an online node to open a terminal.";
            return null;
        }

        Problem = string.Empty;
        return new(host.Link, place.Path, draft) { DraftAvailable = IsDraftAvailable };
    }

    /// <summary>Prepares idle controls for a known project host even while it reconnects.</summary>
    /// <param name="draft">Adds reviewed output to the prompt.</param>
    /// <returns>The terminal context, or null for an unknown host.</returns>
    internal TerminalViewModel? PrepareTerminal(Action<string> draft) =>
        Place is { } place && owner.FindHost(place.HostId) is { } host ? new(host.Link, place.Path, draft) { DraftAvailable = IsDraftAvailable } : null;

    /// <summary>Reads a workspace diff without changing the main comparison selection.</summary>
    /// <param name="path">The project-relative changed file.</param>
    /// <param name="token">The tab lifetime.</param>
    /// <returns>The diff and any host error.</returns>
    internal async Task<(string Text, string Error)> ReadWorkspaceDiffAsync(string path, CancellationToken token)
    {
        if (Place is not { } place || owner.FindHost(place.HostId) is not { IsOnline: true } host)
        {
            return (string.Empty, "Select an online project host to read changes.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(WorkspaceDiffTimeoutSeconds));
        var reply = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.ShowChanges, place.Path) { Paths = [path] }, timeout.Token);
        return (reply.Text, reply.Problem);
    }

    /// <summary>Sends a command to a host.</summary>
    /// <param name="host">The host.</param>
    /// <param name="command">The command.</param>
    /// <returns>The answer, or <see langword="null"/> when there is none, and what went wrong.</returns>
    private static async Task<(ProjectAnswer? Answer, string Problem)> CallAsync(HostViewModel host, ProjectCommand command)
    {
        try
        {
            var answer = await HostCalls.RunProjectAsync(host.Link, command, CancellationToken.None);
            return (answer, answer.Problem);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            return (null, $"{host.Name}: {exception.Message}");
        }
    }

    /// <summary>Finds the folder on a host, or the first one.</summary>
    /// <param name="hostId">The host.</param>
    /// <returns>The folder, or <see langword="null"/> when no known host has the project.</returns>
    private PlaceViewModel? Find(Guid? hostId)
    {
        foreach (var place in Places)
        {
            if (place.HostId == hostId)
            {
                return place;
            }
        }

        return Places.Count > 0 ? Places[0] : null;
    }

    /// <summary>Lists the files for the next commit.</summary>
    /// <returns>The paths.</returns>
    private string[] ListChosen()
    {
        var paths = new List<string>(Changes.Count);
        foreach (var change in Changes)
        {
            if (change.IsChosen)
            {
                paths.Add(change.Path);
            }
        }

        return [.. paths];
    }

    /// <summary>Lists the files with conflicts.</summary>
    /// <returns>The paths.</returns>
    private List<string> ListConflicts()
    {
        var paths = new List<string>();
        foreach (var change in Changes)
        {
            if (change.HasConflict)
            {
                paths.Add(change.Path);
            }
        }

        return paths;
    }

    /// <summary>Shows how a file changed.</summary>
    /// <param name="change">The file.</param>
    /// <returns>A task that ends when it is shown.</returns>
    private async Task CompareAsync(ChangeViewModel change)
    {
        if (Place is not { } place || owner.FindHost(place.HostId) is not { } host)
        {
            return;
        }

        // The lines of the same file stay until the new ones are there.
        ComparisonText = Comparison.Length == 0 ? "Reading the changes…" : string.Empty;
        var number = ++_compared;
        var (answer, problem) = await CallAsync(host, new(ProjectAction.ShowChanges, place.Path) { Paths = [change.Path] });
        if (Change != change || number != _compared)
        {
            // The user has gone on, or a newer question about the same file is on its way or was answered first.
            return;
        }

        Comparison = DiffLine.Split(answer?.Text ?? string.Empty);
        Review.Show($"{place.HostId}/{place.Path}/{change.Path}", problem.Length == 0 ? Comparison : []);
        ComparisonText = (Comparison.Length, problem.Length) switch
        {
            (not 0, _) => string.Empty,
            (_, not 0) => problem,
            _ => "There are no lines to compare.",
        };
    }

    /// <summary>Runs a command in the folder and shows the state afterwards.</summary>
    /// <param name="command">The command without the folder.</param>
    /// <returns>Whether it worked.</returns>
    private async Task<bool> RunAsync(ProjectCommand command)
    {
        if (Place is not { } place || owner.FindHost(place.HostId) is not { } host)
        {
            Problem = "No host that has this project is known.";
            return false;
        }

        var number = ++_asked;
        if (await AskAsync(host, command with { Folder = place.Path }) is not { } answer)
        {
            return false;
        }

        if (command.Action != ProjectAction.Read)
        {
            Note = answer.Problem.Length == 0 ? answer.Text : string.Empty;
        }

        // A slow answer to an older question must not replace a newer state.
        if (number > _shown)
        {
            _shown = number;
            Show(answer);
        }

        return answer.Problem.Length == 0;
    }

    /// <summary>Asks a host and shows what went wrong.</summary>
    /// <param name="host">The host.</param>
    /// <param name="command">The command.</param>
    /// <returns>The answer, or <see langword="null"/> when there is none.</returns>
    private async Task<ProjectAnswer?> AskAsync(HostViewModel host, ProjectCommand command)
    {
        // The state can be read beside a command, so the end of one is not the end of the other.
        var count = command.Action == ProjectAction.Read ? 0 : 1;
        _commands += count;
        IsBusy = _commands > 0;
        try
        {
            (var answer, Problem) = await CallAsync(host, command);
            return answer;
        }
        finally
        {
            _commands -= count;
            IsBusy = _commands > 0;
        }
    }

    /// <summary>Shows a state.</summary>
    /// <param name="answer">What the host says.</param>
    private void Show(ProjectAnswer answer)
    {
        _isShowing = true;
        Review.Invalidate();
        _state = answer.State;
        IsPlainFolder = _state is null && answer.Problem.Length == 0;
        ShowChanges(_state?.Files ?? []);
        foreach (var name in (ReadOnlySpan<string>)
            [
                nameof(IsRepository), nameof(Branches), nameof(PullText), nameof(PushText), nameof(HasRemote), nameof(HasRepositoryWorkspace), nameof(IsMerging), nameof(MergeText),
                nameof(HasConflicts), nameof(ChangesTitle), nameof(HasChanges), nameof(CanCommit), nameof(IsComparing),
            ])
        {
            Raise(name);
        }

        // The list of branches must be there before one of them can be selected.
        Branch = _state?.Branch;
        Raise(nameof(Branch));
        _isShowing = false;
        if (_state is null || _state.Remote == Info.Remote)
        {
            return;
        }

        Info = Info with { Remote = _state.Remote };
        Raise(nameof(HasOthers));
        save();
    }

    /// <summary>Shows the changed files. Files the user left out stay left out.</summary>
    /// <param name="files">The files.</param>
    private void ShowChanges(ChangedFile[] files)
    {
        var skipped = new HashSet<string>();
        foreach (var change in Changes)
        {
            _ = change.IsChosen || skipped.Add(change.Path);
        }

        var shown = Change?.Path;
        Changes.Clear();
        foreach (var file in files)
        {
            Changes.Add(new(file, !skipped.Contains(file.Path)));
        }

        Change = null;
        foreach (var change in Changes)
        {
            Change = change.Path == shown ? change : Change;
        }

        if (Change is { } current)
        {
            _ = CompareAsync(current);
        }
        else
        {
            Review.Invalidate();
            Comparison = [];
        }
    }

    /// <summary>Checks the destination before copying reviewed output from a modeless terminal.</summary>
    /// <returns>Whether the draft still belongs to this project.</returns>
    private bool IsDraftAvailable() => owner is not MainViewModel main
        || (main.Projects.Selected == this && (main.Selected is null || main.Selected.Project?.Id == Info.Id));
}
