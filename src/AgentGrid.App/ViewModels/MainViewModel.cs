// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Network;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.App.ViewModels;

/// <summary>Is the master: it knows the hosts, starts tasks and follows them.</summary>
internal sealed partial class MainViewModel : ViewModel, IHostOwner, IProjectOwner, IScheduleOwner, IQueueOwner, IAsyncDisposable
{
    /// <summary>How long a host may take to accept a message for a task.</summary>
    private static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Keeps the settings.</summary>
    private readonly MasterStore _store;

    /// <summary>Applies the theme.</summary>
    private readonly ThemeService _themes;

    /// <summary>Runs work on the user interface's thread.</summary>
    private readonly ISequencer _sequencer;

    /// <summary>Collects the events of all hosts.</summary>
    private readonly Inbox _inbox;

    /// <summary>Brings the version of this program to the hosts.</summary>
    private readonly UpdateQueue _updates;

    /// <summary>The conversations by task.</summary>
    private readonly Dictionary<Guid, ThreadViewModel> _threads = [];

    /// <summary>Requests whose complete earlier history was restored locally.</summary>
    private readonly HashSet<Guid> _restored = [];

    /// <summary>The short questions to single agents.</summary>
    private readonly QuickRuns _quick = new();

    /// <summary>Chooses who leads a task.</summary>
    private readonly OrchestratorLine _line;

    /// <summary>Whether applied host events await the end-of-frame durable snapshot.</summary>
    private bool _historyDirty;

    /// <summary>The settings.</summary>
    private MasterSettings _settings;

    /// <summary>Whether ranks are being changed.</summary>
    private bool _isRanking;

    /// <summary>The tasks that wait for others whose host has not been reached yet.</summary>
    private QueuedTask[] _unclaimed;

    /// <summary>The task and message awaiting confirmation from its leader.</summary>
    private (Guid Run, string Text) _told = (Guid.Empty, string.Empty);

    /// <summary>Ends when the host has that message.</summary>
    private TaskCompletionSource? _arrival;

    /// <summary>Initializes a new instance of the <see cref="MainViewModel"/> class.</summary>
    /// <param name="store">Keeps the settings.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="themes">Applies the theme.</param>
    /// <param name="local">This machine's node, or <see langword="null"/> when it could not start.</param>
    /// <param name="sequencer">Runs work on the user interface's thread.</param>
    /// <param name="library">Loads the files that hosts need for this program's version, or <see langword="null"/> when they get none.</param>
    /// <param name="restart">Starts this program again, or <see langword="null"/> when it never has to.</param>
    public MainViewModel(
        MasterStore store,
        MasterSettings settings,
        ThemeService themes,
        LocalNode? local,
        ISequencer sequencer,
        Task<UpdateLibrary?>? library = null,
        ProgramRestart? restart = null)
    {
        _store = store;
        _settings = settings;
        Remotes = new(Add, id => FindHost(id)?.Saved);

        // Tasks from before version 0.4.1 have no number yet.
        _unclaimed = Array.ConvertAll(settings.Queue, static task => task.Id == Guid.Empty ? task with { Id = Guid.NewGuid() } : task);
        _themes = themes;
        _sequencer = sequencer;
        _inbox = new(sequencer, OnEvent, SavePendingConversations);
        Composer = new(store.PastedPath);
        (Tailnet, Search, Wake) = LocalNode.ListWays(local);
        Settings = new(local, Tailnet);
        if (Settings.Cloud.Codex is { } cloud)
        {
            cloud.Register = RegisterHostedWorker;
        }

        Nearby = new(Search, Describe, (neighbor, code) => Pairing.AddAsync(neighbor, code, Add));
        Settings.Connect.OnNearby = () => _ = Nearby.SearchAsync();
        library ??= Task.FromResult<UpdateLibrary?>(null);
        _updates = new(library, TimeProvider.System) { IsAutomatic = settings.UpdatesHosts };
        _ = ShowLibraryAsync(library);
        if (local is not null)
        {
            var endpoint = local.Endpoint;
            var own = new SavedHost(local.Id, local.Name, endpoint.Hosts[0], endpoint.Port, endpoint.Fingerprint, endpoint.Token) { Addresses = endpoint.Hosts };
            Hosts.Add(CreateHost(own, isLocal: true));
            Settings.Missing = Hosts[0].Missing;
        }

        foreach (var host in settings.Hosts)
        {
            Hosts.Add(CreateHost(host, isLocal: false));
            Remotes.Restore(host);
        }

        var update = Hosts is [{ IsLocal: true } first, ..] ? first.Update : null;
        OwnUpdate = new(update, local, restart ?? new(static () => false, static () => false));
        Attention = new(settings.Notices, SaveNotices, Open);
        Release = new(update) { IsAutomatic = settings.FindsUpdates, Preview = settings.PreviewReleases };
        FollowUpdates(update);
        Projects = CreateProjects();
        InitializePreferences();
        Tasks = CreateTasks();
        _line = new(Orchestrators);
        ProviderCommands = new(Composer, CommandOwner);
        Composer.PropertyChanged += OnCommandDraft;
        (Panel, RightPanel) = CreatePanels(settings);
        Spelling = new(settings.Spelling, spelling => Change(known => known with { Spelling = spelling }));
        Settings.OnOpened = Spelling.Check;
        Schedule = CreateSchedule();
        RestoreDesktop();
    }

    /// <summary>Gets the name of the program with its version.</summary>
    public static string Title { get; } = $"AgentGrid - V{ProgramVersion.Shorten(ProgramVersion.Current).Split('-')[0]}";

    /// <summary>Gets the hosts.</summary>
    public ObservableCollection<HostViewModel> Hosts { get; } = [];

    /// <summary>Gets whether every known agent is disabled for this grid.</summary>
    public bool NoEnabledNodes { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    public ITailnet Tailnet { get; }

    /// <inheritdoc/>
    public INodeSearch? Search { get; }

    /// <inheritdoc/>
    public Func<string, string, Task<string>> Wake { get; }

    /// <summary>Gets the computers in the local network.</summary>
    public NearbyViewModel Nearby { get; }

    /// <summary>Gets the question before something is deleted.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets the panel with the projects and tasks.</summary>
    public PanelViewModel Panel { get; }

    /// <summary>Gets the panel with grid, project, memory and browser details.</summary>
    public PanelViewModel RightPanel { get; }

    /// <summary>Gets what checks the prompt for spelling.</summary>
    public SpellingViewModel Spelling { get; }

    /// <summary>Gets the conversations under the names of their projects.</summary>
    public TaskListViewModel Tasks { get; }

    /// <summary>Gets the conversations, newest first.</summary>
    public ObservableCollection<ThreadViewModel> Threads => Tasks.Threads;

    /// <summary>Gets the nodes that may lead, in order.</summary>
    public ObservableCollection<NodeViewModel> Orchestrators { get; } = [];

    /// <summary>Gets which computer runs scheduled and unfinished tasks.</summary>
    public string DutyTitle { get; private set => Set(ref field, value); } = "No computer runs scheduled and unfinished tasks yet";

    /// <summary>Gets or sets the conversation that is shown.</summary>
    public ThreadViewModel? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Composer.Device = null;
            ApplyEnvironmentTheme();
            Raise(nameof(AccountOwner));
            Raise(nameof(IsStart));
            Error = string.Empty;
            Tasks.Select(value);
            ShowWorkerLabels();
            _memory?.SelectionChanged();
            _browser?.SelectionChanged();
        }
    }

    /// <summary>Gets a value indicating whether no conversation is shown.</summary>
    public bool IsStart => Selected is null;

    /// <summary>Gets what the user is about to send.</summary>
    public ComposerViewModel Composer { get; }

    /// <summary>Gets commands for the current provider.</summary>
    public ProviderCommandsViewModel ProviderCommands { get; }

    /// <summary>Gets the settings.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Gets the projects.</summary>
    public ProjectListViewModel Projects { get; }

    /// <summary>Gets another version of this program that is ready.</summary>
    public OwnUpdateViewModel OwnUpdate { get; }

    /// <summary>Gets the newest version of this program on GitHub.</summary>
    public ReleaseViewModel Release { get; }

    /// <summary>Gets what tells the user that the grid needs them.</summary>
    public AttentionViewModel Attention { get; }

    /// <summary>Gets cross-project activity and local task organisation.</summary>
    public InboxViewModel Inbox => field ??= new(this, _settings.MutedWorkspaces, SaveConversations);

    /// <summary>Gets the tasks that start at set times.</summary>
    public ScheduleViewModel Schedule { get; }

    /// <summary>Gets or sets a value indicating whether the program goes on when the user closes its window.</summary>
    public bool StaysOpen
    {
        get => _settings.StaysOpen;
        set
        {
            Change(known => known with { StaysOpen = value });
            Raise(nameof(StaysOpen));
        }
    }

    /// <summary>Gets or sets a value indicating whether Enter queues a prompt while a task runs.</summary>
    public bool QueuesByDefault
    {
        get => _settings.QueuesByDefault;
        set
        {
            Change(known => known with { QueuesByDefault = value });
            Raise(nameof(QueuesByDefault));
        }
    }

    /// <summary>Gets or sets a value indicating whether signed previews are offered alongside stable releases.</summary>
    public bool PreviewReleases
    {
        get => Release.Preview;
        set
        {
            if (value == Release.Preview || Release.IsBusy)
            {
                return;
            }

            Change(known => known with { PreviewReleases = value });
            Release.Preview = value;
            Raise(nameof(PreviewReleases));
        }
    }

    /// <summary>Gets or sets a value indicating whether to look for new versions of this program.</summary>
    public bool FindsUpdates
    {
        get => _settings.FindsUpdates;
        set
        {
            Change(known => known with { FindsUpdates = value });
            Release.IsAutomatic = value;
            Raise(nameof(FindsUpdates));
        }
    }

    /// <summary>Gets or sets a value indicating whether hosts with an older version get the one of this program.</summary>
    public bool UpdatesHosts
    {
        get => _settings.UpdatesHosts;
        set
        {
            if (value == _settings.UpdatesHosts)
            {
                return;
            }

            Change(known => known with { UpdatesHosts = value });
            Raise(nameof(UpdatesHosts));
            SetAutomatic(value);
        }
    }

    /// <summary>Gets what hosts can get from this program in words.</summary>
    public string UpdatesText { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether files are on their way to the hosts.</summary>
    public bool IsSending
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets what keeps a task from starting.</summary>
    public string Error { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets who will work on the next task.</summary>
    public string Team { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether a pairing code is being used now.</summary>
    public bool IsPairing { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the pairing code the user enters.</summary>
    public string Ticket
    {
        get;
        set
        {
            if (Set(ref field, value ?? string.Empty))
            {
                // What was said about the last code does not apply to the next one.
                PairingMessage = string.Empty;
            }
        }
    } = string.Empty;

    /// <summary>Gets how pairing went.</summary>
    public string PairingMessage { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether this computer should not be turned off, because agents work on it.</summary>
    public bool HoldsShutdown => Settings.Local is { MayHoldShutdown: true } && Hosts.Count > 0 && Hosts[0] is { IsLocal: true, IsBusy: true };

    /// <summary>Gets or sets the theme.</summary>
    public ThemeChoice Theme
    {
        get => _settings.Theme;
        set
        {
            Change(known => known with { Theme = value });
            ApplyEnvironmentTheme();
            Raise(nameof(Theme));
            Raise(nameof(ThemeIndex));
        }
    }

    /// <summary>Gets or sets the position of the theme among the buttons.</summary>
    public int ThemeIndex
    {
        get => (int)Theme;
        set
        {
            var theme = (ThemeChoice)value;
            if (theme != Theme && Enum.IsDefined(theme))
            {
                Theme = theme;
            }
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _inbox.Close();
        DisposeTeams();
        if (_mobile is not null)
        {
            await _mobile.DisposeAsync();
        }

        _access?.Dispose();
        await StopMachinesAsync();
        Remotes.Dispose();
        StopWorkflows();
        await StopAutomationAsync();
        Inbox.Close();
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await CloseBoardsAsync();

        if (_editorBridge is not null)
        {
            await _editorBridge.DisposeAsync();
        }

        SaveConversations();
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        Composer.PropertyChanged -= OnCommandDraft;
        Composer.Dispose();
        Release.Dispose();
        _updates.Dispose();
        foreach (var host in Hosts)
        {
            await host.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public NodeSetup? FindSetup(Guid hostId, string installationId) =>
        Array.Find(_settings.Nodes, node => node.HostId == hostId && node.InstallationId == installationId);

    /// <inheritdoc/>
    public void OnNodesChanged()
    {
        if (_isRanking)
        {
            return;
        }

        RankOrchestrators();
        var nodes = ListNodes();
        Settings.SetNodes(nodes);
        NoEnabledNodes = nodes.Count > 0 && !nodes.Exists(static node => node.IsEnabledForWork);
        ShowWorkerLabels();
        SaveNodes();
        ShowTeam();
        ShareSchedule();
        AdvanceAll();
    }

    /// <inheritdoc/>
    public void OnHostOnline()
    {
        _services?.Refresh();
        ReplayCheckpointDeletions();
        ShareGrid();
        ShowTeam();
        _ = Projects.Selected.OpenAsync();
    }

    /// <inheritdoc/>
    public void OnAgenda(HostViewModel host, ScheduledTask[] tasks, bool isFirst)
    {
        if (_machinesByHost.ContainsKey(host.Saved.Id))
        {
            return;
        }

        Schedule.Learn(host, tasks);
        if (isFirst)
        {
            ShareSchedule();
        }
    }

    /// <inheritdoc/>
    public HostViewModel? FindDuty(ScheduledTask task)
    {
        var project = Projects.Find(task.ProjectId);
        if (project.Info.Id != task.ProjectId)
        {
            return null;
        }

        // A host that cannot be reached keeps its duty. It starts the task without this program.
        var line = Array.FindAll(_settings.Nodes, node => node.Rank != 0 && FindHost(node.HostId) is not null);
        Array.Sort(line, static (left, right) => left.Rank.CompareTo(right.Rank));
        return Array.Find(line, node => project.IsNone || project.Info.FindFolder(node.HostId).Length > 0) is { } first ? FindHost(first.HostId) : null;
    }

    /// <inheritdoc/>
    public void OnDiskChanged(HostViewModel host)
    {
        if (host.IsDiskLow)
        {
            Attention.Tell(new($"{host.DiskTag} on {host.Name}", host.DiskWarning, Settings.ShowHosts, IsUrgent: true));
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckVersion(HostViewModel host, string version) => _ = _updates.CheckAsync(host.Update, version);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Update(HostUpdateViewModel host, UpdateWish wish) => _updates.Add(host, wish, isAsked: true);

    /// <inheritdoc/>
    public void Save(SavedHost saved)
    {
        // The host on this machine is not in the list, because it is always found.
        Change(known => known with { Hosts = Array.ConvertAll(_settings.Hosts, host => host.Id == saved.Id ? saved : host) });

        // The other hosts call this one for sub-tasks, so they need its new addresses as well.
        ShareGrid();
    }

    /// <summary>Finds a host.</summary>
    /// <param name="hostId">The host.</param>
    /// <returns>The host, or <see langword="null"/>.</returns>
    public HostViewModel? FindHost(Guid hostId)
    {
        foreach (var host in Hosts)
        {
            if (host.Saved.Id == hostId)
            {
                return host;
            }
        }

        return _machinesByHost.GetValueOrDefault(hostId);
    }

    /// <inheritdoc/>
    public void SaveProjects(ProjectInfo[] projects, Guid selected)
    {
        Change(known => known with { Projects = projects, ProjectId = selected });
        _services?.Refresh();
        Tasks.Arrange();
        ShowTeam();
        ShareSchedule();
    }

    /// <inheritdoc/>
    public string Run(ScheduledTask task)
    {
        var project = Projects.Find(task.ProjectId);
        if (project.Info.Id != task.ProjectId)
        {
            return "Its project is not on the list any more. Change the task to choose another one.";
        }

        var line = _line.List(project);
        if (line.Length == 0)
        {
            return "Waits until an orchestrator is ready.";
        }

        if (RejectSecrets(task.Prompt))
        {
            return ComposerViewModel.SecretWarning;
        }

        var host = FindHost(line[0].HostId)!;
        var request = CreateRequest(task.Prompt, line, null, project, out var summary) with { IsGoal = task.IsGoal, Budget = task.Budget, OrderId = task.Id };
        summary = summary with { OrderId = task.Id };
        if (!host.Link.StartTask(request))
        {
            return $"Waits until {host.Name} can be reached.";
        }

        Follow(summary, host.Saved.Id, null).Leader = line[0];
        return string.Empty;
    }

    /// <inheritdoc/>
    public void SaveSchedule(ScheduledTask[] tasks, bool isChanged)
    {
        Change(known => known with { Schedule = tasks });
        if (isChanged)
        {
            ShareSchedule();
        }
    }

    /// <inheritdoc/>
    public Task<string> AskAgentAsync(Guid hostId, string folder, string prompt)
    {
        var host = FindHost(hostId);
        var node = FindReader(host);
        return host is null || node is null ? Task.FromResult(string.Empty) : _quick.AskAsync(host.Link, node.ToReader(folder), prompt, FindLocalId());
    }

    /// <inheritdoc/>
    public void SaveQueues()
    {
        var tasks = new List<QueuedTask>(_unclaimed);
        foreach (var thread in Threads)
        {
            thread.Queue.Save(tasks);
        }

        Change(known => known with { Queue = [.. tasks], Conversations = CaptureConversations() });
        ShareQueues();
    }

    /// <inheritdoc/>
    public void Advance(ThreadViewModel thread)
    {
        if (thread.IsActive || thread.Queue is not { HasItems: true, IsHeld: false })
        {
            return;
        }

        if (thread.Main.Phase == RunPhase.Completed && FindHost(thread.HostId) is { Link.KeepsAgenda: true })
        {
            // The host goes on by itself, whether this program runs or not.
            return;
        }

        var line = FindPlace(thread) is { } place ? _line.Keep(_line.List(place), thread) : [];
        if (line.Length > 0 && Start(thread.Queue.Items[0].Task, line, thread, FindPlace(thread)!) is not null)
        {
            thread.Queue.OnStarted();
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Steer(ThreadViewModel thread, QueuedTaskViewModel item) => _ = SteerAsync(thread, item);

    /// <inheritdoc/>
    public bool TryEdit(QueuedTaskViewModel item)
    {
        if (Composer.HasDraft)
        {
            Error = "Send or delete the text in the box first.";
            return false;
        }

        (Composer.Prompt, Composer.IsGoal) = (item.Prompt, item.Task.IsGoal);
        Composer.Device = item.Task.Device;
        Composer.Budget.Show(item.Task.Budget);
        Composer.SharedMemory = item.Task.SharedMemory;
        Composer.AllowCloudMemory = item.Task.SharedMemory && item.Task.AllowCloudMemory;
        return true;
    }

    /// <inheritdoc/>
    public void Ask(string prompt)
    {
        StartNew();
        Composer.Prompt = prompt;
        _ = SendAsync();
    }

    /// <summary>Shows a conversation and opens its project.</summary>
    /// <param name="thread">The conversation.</param>
    internal void Open(ThreadViewModel thread)
    {
        Inbox.Visit(thread);
        Selected = thread;
        Panel.Fold();

        // A click with the Ctrl key takes the mark away from the task that is shown.
        Tasks.Select(thread);
        if (thread.IsProjectKnown)
        {
            Projects.Open(thread.Project);
        }

        Projects.Selected.CloseComparison();
    }

    /// <summary>Changes what the master remembers.</summary>
    /// <param name="change">Changes it.</param>
    internal void Change(Func<MasterSettings, MasterSettings> change)
    {
        _settings = change(_settings);
        _store.Save(_settings);
    }

    /// <summary>Forgets a conversation here and at its hosts. A host that is away hears of it when it is back.</summary>
    /// <param name="thread">The conversation.</param>
    internal void Forget(ThreadViewModel thread)
    {
        foreach (var taskId in thread.TaskIds)
        {
            _ = _threads.Remove(taskId);
            _ = _restored.Remove(taskId);
            foreach (var host in Hosts)
            {
                host.Link.ForgetRun(taskId);
            }
        }

        Tasks.Remove(thread);
        Inbox.Refresh();
        Selected = Selected == thread ? null : Selected;
        SaveConversations();
    }

    /// <summary>Shows the start page.</summary>
    internal void StartNew()
    {
        Inbox.Close();
        Panel.Fold();
        Selected = null;
        Projects.Selected.CloseComparison();
    }

    /// <summary>Tells the user, once, that the program goes on without its window.</summary>
    internal void ShowTrayNotice()
    {
        if (_settings.KnowsTray)
        {
            return;
        }

        Change(static known => known with { KnowsTray = true });
        Attention.Tell(new(
            "AgentGrid keeps running",
            "Your tasks go on, and AgentGrid tells you when it needs you. Find it next to the clock, or start it again to see its window. Settings, General turns this off.",
            static () => { },
            IsUrgent: false));
    }

    /// <summary>Lets a node lead, as the last one in line, or takes it out of the line.</summary>
    /// <param name="node">The node.</param>
    internal void ToggleOrchestrator(NodeViewModel node)
    {
        var last = 0;
        foreach (var known in _settings.Nodes)
        {
            last = Math.Max(last, known.Rank);
        }

        node.Rank = node.IsOrchestrator ? 0 : last + 1;
    }

    /// <summary>Lets an orchestrator lead before the one above it.</summary>
    /// <param name="node">The orchestrator.</param>
    internal void MoveUp(NodeViewModel node)
    {
        var place = Orchestrators.IndexOf(node);
        if (place <= 0)
        {
            return;
        }

        _isRanking = true;
        var above = Orchestrators[place - 1];
        (above.Rank, node.Rank) = (node.Rank, above.Rank);
        _isRanking = false;
        OnNodesChanged();
    }

    /// <summary>Stops the task that is shown.</summary>
    internal void Stop()
    {
        if (Selected is { } thread)
        {
            FindHost(thread.HostId)?.Link.CancelRun(thread.TaskId);
        }
    }

    /// <summary>Pauses the task that is shown.</summary>
    internal void Pause()
    {
        if (Selected is { CanPause: true } thread)
        {
            FindHost(thread.HostId)?.Link.SetPaused(thread.TaskId, true);
        }
    }

    /// <summary>Resumes the task that is shown.</summary>
    internal void Resume()
    {
        if (Selected is { CanResume: true } thread)
        {
            FindHost(thread.HostId)?.Link.SetPaused(thread.TaskId, false);
        }
    }

    /// <summary>Checks project reference availability without altering validation messages.</summary>
    /// <returns>Whether a source host is attached and online.</returns>
    internal bool CanReferenceProject() => Projects.Selected.Place is { } place && FindHost(place.HostId) is { IsOnline: true };

    /// <summary>Gets available prompt suggestions without changing the current tool selection.</summary>
    /// <returns>The available suggestions.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal IEnumerable<ToolViewModel> ListPromptTools() => ComposerViewModel.CollectTools(ListNodes(), static () => { }).Values;

    /// <summary>Lists the skills and MCP servers of the grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowTools() => Composer.ShowTools(ListNodes());

    /// <summary>Pairs the host whose code was entered.</summary>
    /// <returns>A task that ends when the host is paired or has refused.</returns>
    internal async Task PairAsync()
    {
        // A code works once, so the second click of a double click must not use it again.
        if (IsPairing || (Ticket.Length == 0 && PairingMessage.Length > 0))
        {
            return;
        }

        if (!PairingTicket.TryParse(Ticket.Trim(), out var ticket))
        {
            PairingMessage = "This is not a pairing code. Run agentgrid-node pair on the other computer and paste the line it shows.";
            return;
        }

        // Both computers show the same steps, so the code can end up in the program that created it.
        if (Hosts is [{ IsLocal: true } here, ..] && here.Saved.Fingerprint == ticket.Fingerprint)
        {
            PairingMessage = "This code belongs to this computer. Paste it into AgentGrid on the other one.";
            return;
        }

        (IsPairing, PairingMessage) = (true, "Pairing…");
        var (message, isDone) = await Pairing.AddAsync(ticket, Add);
        Ticket = isDone ? string.Empty : Ticket;
        (IsPairing, PairingMessage) = (false, message);
    }

    /// <summary>Says what is known about a computer in the local network. One that has got another address is used at the new one.</summary>
    /// <param name="neighbor">The computer.</param>
    /// <returns>The words, an empty string when it is new, or <see langword="null"/> for this computer.</returns>
    private string? Describe(Neighbor neighbor)
    {
        foreach (var host in Hosts)
        {
            if (host.Saved.Fingerprint == neighbor.Fingerprint)
            {
                return host.Follow(neighbor.Address);
            }
        }

        return string.Empty;
    }

    /// <summary>Creates the list of tasks.</summary>
    /// <returns>The list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private TaskListViewModel CreateTasks() => new(Projects, new TaskKeeper(this));

    /// <summary>Notes that a host has the message that was sent to it.</summary>
    /// <param name="item">What has happened to a task.</param>
    private void NoteArrival(in FeedEvent item)
    {
        if (item.Lane.RunId == _told.Run && item.Value is RunActivity { Title: RunActivity.UserMessage } message && message.Detail == _told.Text)
        {
            _ = _arrival?.TrySetResult();
        }
    }

    /// <summary>Takes what the user has written, with its files, which go to the hosts now.</summary>
    /// <param name="prompt">What the user asks for.</param>
    /// <param name="line">The orchestrators.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The selected device has no usable provider on this task.</exception>
    private async Task<QueuedTask> CreateTaskAsync(string prompt, NodeProfile[] line)
    {
        if (Composer.Device is { } device && !CanReachDevice(device, line))
        {
            throw new InvalidOperationException("Select an available orchestrator or worker on the emulator host, or remove the device.");
        }

        await ValidateReferencesAsync(prompt);
        return new(Guid.Empty, prompt)
        {
            Files = await Composer.SendFilesAsync(FindLinks(line)),
            IsGoal = Composer.IsGoal,
            Device = Composer.Device,
            Tools = Composer.ListPicked(),
            Budget = Composer.Budget.Read(),
            SharedMemory = Composer.SharedMemory,
            AllowCloudMemory = Composer.SharedMemory && Composer.AllowCloudMemory,
        };
    }

    /// <summary>Gives the text in the box to a task that works. It stays there until the host has it.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="text">The message.</param>
    /// <returns>A task that ends when the host has the message, or does not take it.</returns>
    private async Task SteerAsync(ThreadViewModel thread, string text)
    {
        var worker = thread.WorkerContext;
        var run = thread.TaskId;
        if (IsSending)
        {
            return;
        }

        if (FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            Error = "The computer that leads this task cannot be reached. Send the message when it is back.";
            return;
        }

        IsSending = true;
        try
        {
            await ValidateReferencesAsync(text);
            var files = await Composer.SendFilesAsync([host.Link]);
            if (run != thread.TaskId || !CheckContext(thread, worker))
            {
                Error = "The task or node changed. Review the selected activity before sending again.";
                return;
            }

            if (await TellAsync(thread, thread.Contextualize(text), files, includeAnswers: worker is null))
            {
                Composer.Clear();
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"The message was not sent: {exception.Message}";
        }
        finally
        {
            IsSending = false;
        }
    }

    /// <summary>Gives an entry of the queue to a task that works.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="item">The entry.</param>
    /// <returns>A task that ends when the host has the message, or does not take it.</returns>
    private async Task SteerAsync(ThreadViewModel thread, QueuedTaskViewModel item)
    {
        var place = thread.Queue.Items.IndexOf(item);
        if (IsSending || place < 0)
        {
            return;
        }

        // The host must not start it as a task of its own when the running one ends at this moment.
        thread.Queue.Remove(item);
        var wasSent = false;
        try
        {
            wasSent = await TellAsync(thread, item.Prompt, item.Task.Files);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"The queued message was not sent: {exception.Message}";
        }
        finally
        {
            if (!wasSent)
            {
                thread.Queue.Return(item, place);
            }
        }
    }

    /// <summary>Sends a message to a task that works.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="text">The message.</param>
    /// <param name="files">The uploaded files attached to the message.</param>
    /// <param name="includeAnswers">Whether pending question answers join this message.</param>
    /// <returns>Whether the host has it.</returns>
    private async Task<bool> TellAsync(ThreadViewModel thread, string text, Attachment[] files, bool includeAnswers = true)
    {
        if (FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            Error = "The computer that leads this task cannot be reached. Send the message when it is back.";
            return false;
        }

        text = includeAnswers ? thread.Questions.AddAnswers(thread.Main, text) : text;
        if (RejectSecrets(text))
        {
            return false;
        }

        (IsSending, Error, _told) = (true, string.Empty, (thread.TaskId, text));
        _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            host.Link.Tell(thread.TaskId, text, files);
            await _arrival.Task.WaitAsync(MessageTimeout);
            return true;
        }
        catch (TimeoutException)
        {
            Error = $"{host.Name} did not take the message. The task has just ended, or its AgentGrid is older than 0.4.1.";
            return false;
        }
        finally
        {
            (IsSending, _arrival, _told) = (false, null, (Guid.Empty, string.Empty));
        }
    }

    /// <summary>Shows a task from its start.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="run">The task.</param>
    /// <param name="host">The host that leads it.</param>
    private void Restart(ThreadViewModel thread, RunSummary run, HostViewModel host)
    {
        host.Feed.Reset(run.RunId);
        thread.Restart(run, host.Saved.Id);
        Tasks.Arrange();
        if (run.Leader.Length == 0)
        {
            thread.Main.SetNode(host.Name);
        }
    }

    /// <summary>Changes whether hosts are updated without a question.</summary>
    /// <param name="isAutomatic">Whether they are.</param>
    private void SetAutomatic(bool isAutomatic)
    {
        _updates.IsAutomatic = isAutomatic;
        foreach (var host in Hosts)
        {
            if (isAutomatic && host.Update.IsOutdated)
            {
                _updates.Add(host.Update, UpdateWish.None, isAsked: false);
            }
        }
    }

    /// <summary>Shows another version of this program when this computer reports one.</summary>
    /// <param name="property">What has changed.</param>
    private void RefreshOwnUpdate(string? property)
    {
        if (property == nameof(HostUpdateViewModel.Status))
        {
            OwnUpdate.Refresh();
        }
        else if (property == nameof(HostUpdateViewModel.Text))
        {
            Release.Refresh();
        }
    }

    /// <summary>Shows whether this program can update hosts.</summary>
    /// <param name="library">Loads the files of this version.</param>
    /// <returns>A task that ends when that is known.</returns>
    private async Task ShowLibraryAsync(Task<UpdateLibrary?> library)
    {
        if (await library is not { } files)
        {
            UpdatesText = "This AgentGrid does not come from a release, so it has no signed files for other computers.";
            return;
        }

        UpdatesText = ReleaseSource.IsAllowed(files.Version, preview: false)
            ? $"A computer with an older version gets AgentGrid {files.Version} from here. It installs it when no agent works on it, and goes back to its old version when the new one does not work."
            : "Preview builds are never sent automatically. Review each host before requesting its update.";
    }

    /// <summary>Finds the conversation that a new prompt continues. A prompt for another project, or for none, starts a task of its own.</summary>
    /// <returns>The conversation, or <see langword="null"/>.</returns>
    private ThreadViewModel? FindContinued()
    {
        if (Selected is not { IsProjectKnown: true } thread)
        {
            return Selected;
        }

        return FindPlace(thread) == Projects.Selected ? thread : null;
    }

    /// <summary>Finds an agent of a host that can answer a short question. The ones that lead are preferred.</summary>
    /// <param name="host">The host.</param>
    /// <returns>The agent, or <see langword="null"/>.</returns>
    private NodeViewModel? FindReader(HostViewModel? host)
    {
        foreach (var node in Orchestrators)
        {
            if (node.IsReady && node.HostId == host?.Saved.Id)
            {
                return node;
            }
        }

        foreach (var node in host?.Nodes ?? [])
        {
            if (node.IsReady)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Remembers how the user hears that the grid needs them.</summary>
    /// <param name="notices">What the user wants.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SaveNotices(NoticeSettings notices) => Change(known => known with { Notices = notices });

    /// <summary>Starts a task.</summary>
    /// <param name="task">What the user asks for.</param>
    /// <param name="line">The orchestrators.</param>
    /// <param name="shown">The conversation to continue, or <see langword="null"/> for a new one.</param>
    /// <param name="place">The project.</param>
    /// <param name="command">A reviewed command on the selected provider.</param>
    /// <param name="explicitAccount">Require recorded installation ownership for session reuse.</param>
    /// <returns>The conversation, or <see langword="null"/> when the host cannot be reached.</returns>
    private ThreadViewModel? Start(QueuedTask task, NodeProfile[] line, ThreadViewModel? shown, ProjectViewModel place, string command = "", bool explicitAccount = false)
    {
        if (RejectSecrets(task.Prompt))
        {
            return null;
        }

        var host = FindHost(line[0].HostId)!;
        var request = CreateRequest(task.Prompt, line, shown, place, out var summary, explicitAccount) with
        {
            ProviderCommand = command,
            Attachments = task.Files,
            IsGoal = task.IsGoal,
            Device = task.Device,
            Tools = task.Tools,
            Budget = task.Budget,
            SharedMemory = task.SharedMemory,
            AllowCloudMemory = task.SharedMemory && task.AllowCloudMemory,
            OrderId = task.Id,
        };
        if (!host.Link.StartTask(request))
        {
            return null;
        }

        var thread = Follow(summary, host.Saved.Id, shown);
        thread.Leader = line[0];
        thread.DeviceConstraint = request.Device is { } selectedDevice ? (request.TaskId, selectedDevice) : null;
        if (request.Device is { } device && FindHost(device.HostId) is { } deviceHost)
        {
            thread.DeviceChoice = (request.TaskId, DeviceHostLabel(deviceHost), device.TargetId);
        }

        thread.SharedMemory = request.SharedMemory;
        thread.AllowCloudMemory = request.AllowCloudMemory;
        SaveConversations();
        return thread;
    }

    /// <summary>Shows a task that the user has just started.</summary>
    /// <param name="thread">The conversation.</param>
    private void ShowStarted(ThreadViewModel thread)
    {
        Selected = thread;
        Projects.Selected.CloseComparison();
        Error = string.Empty;
        Composer.Clear();
    }

    /// <summary>Finds the project of a conversation.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The project, the entry for none, or <see langword="null"/> when the project is not on the list any more.</returns>
    private ProjectViewModel? FindPlace(ThreadViewModel thread) => thread.Project is { } known ? Projects.FindSame(known) : Projects.Items[0];

    /// <summary>Gives a conversation the tasks that were in its queue when the program ended.</summary>
    /// <param name="thread">The conversation.</param>
    private void Claim(ThreadViewModel thread)
    {
        foreach (var task in _unclaimed)
        {
            if (task.TaskId == thread.TaskId)
            {
                thread.Queue.Add(task);
            }
        }

        _unclaimed = Array.FindAll(_unclaimed, task => task.TaskId != thread.TaskId);
    }

    /// <summary>Starts what waits in all queues, because an orchestrator may be ready now.</summary>
    private void AdvanceAll()
    {
        foreach (var thread in (ThreadViewModel[])[.. Threads])
        {
            Advance(thread);
        }
    }

    /// <summary>Finds the connections to the hosts of orchestrators that are online, so that each can take over with the files.</summary>
    /// <param name="line">The orchestrators.</param>
    /// <returns>The connections.</returns>
    private List<NodeLink> FindLinks(NodeProfile[] line)
    {
        var links = new List<NodeLink>();
        foreach (var node in line)
        {
            if (FindHost(node.HostId) is { IsOnline: true } host && !links.Contains(host.Link))
            {
                links.Add(host.Link);
            }
        }

        return links;
    }

    /// <summary>Creates the request for a task.</summary>
    /// <param name="prompt">What the user asks for.</param>
    /// <param name="line">The orchestrators.</param>
    /// <param name="thread">The conversation it continues, or <see langword="null"/>.</param>
    /// <param name="place">The project.</param>
    /// <param name="summary">Describes the task before its host does.</param>
    /// <param name="explicitAccount">Require recorded installation ownership for session reuse.</param>
    /// <returns>The request.</returns>
    private TaskRequest CreateRequest(string prompt, NodeProfile[] line, ThreadViewModel? thread, ProjectViewModel place, out RunSummary summary, bool explicitAccount = false)
    {
        // Only the same agent can continue its own conversation. Another one gets the text of it.
        var isSameLeader = _line.HasLed(line[0], thread, explicitAccount);
        var session = isSameLeader ? thread!.Session : string.Empty;
        var history = thread is null || session.Length > 0 ? string.Empty : thread.CreateHistory();
        var project = place.IsNone ? null : place.Info;
        summary = new(Guid.NewGuid(), IsTask: true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, Leader = $"{line[0].Name} on {FindHost(line[0].HostId)?.Name}" };
        return new(summary.RunId, prompt, line, ListWorkers(), session, history) { MasterHostId = FindLocalId(), Project = project, PreviousId = thread?.TaskId ?? Guid.Empty };
    }

    /// <summary>Finds the node of this computer.</summary>
    /// <returns>Its identifier, or an empty one when this computer has none.</returns>
    private Guid FindLocalId()
    {
        foreach (var host in Hosts)
        {
            if (host.IsLocal)
            {
                return host.Saved.Id;
            }
        }

        return Guid.Empty;
    }

    /// <summary>Creates the list of projects.</summary>
    /// <returns>The list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ProjectListViewModel CreateProjects() => new(this, _settings.Projects, _settings.ProjectId);

    /// <summary>Creates the list of scheduled tasks.</summary>
    /// <returns>The list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ScheduleViewModel CreateSchedule() => new(this, Projects, _settings.Schedule, TimeProvider.System);

    /// <summary>Creates a host.</summary>
    /// <param name="saved">What the master remembers of it.</param>
    /// <param name="isLocal">Whether the host is this machine.</param>
    /// <returns>The host.</returns>
    private HostViewModel CreateHost(SavedHost saved, bool isLocal) => new(saved, isLocal, _inbox, _sequencer, this);

    /// <summary>Lists all nodes.</summary>
    /// <returns>The nodes.</returns>
    private List<NodeViewModel> ListNodes()
    {
        var nodes = new List<NodeViewModel>();
        foreach (var host in Hosts)
        {
            nodes.AddRange(host.Nodes);
        }

        return nodes;
    }

    /// <summary>Lists the nodes orchestrators may give work to.</summary>
    /// <returns>The nodes.</returns>
    private NodeProfile[] ListWorkers()
    {
        var workers = new List<NodeProfile>();
        foreach (var node in ListNodes())
        {
            if (node.IsWorker)
            {
                workers.Add(node.ToProfile());
            }
        }

        return [.. workers];
    }

    /// <summary>Numbers the orchestrators from one. Without any, the first node that is ready leads.</summary>
    private void RankOrchestrators()
    {
        var nodes = ListNodes();
        var line = nodes.FindAll(static node => node.Rank != 0);

        // The place of an orchestrator whose host has not been reached yet stays free.
        var absent = Array.FindAll(_settings.Nodes, node => node.Rank != 0 && FindHost(node.HostId) is { Nodes.Count: 0 });
        if (line.Count == 0 && absent.Length == 0 && nodes.Find(static node => node.IsWorker && node.IsReady) is { } first)
        {
            line.Add(first);
        }

        line.Sort(static (left, right) => left.Rank.CompareTo(right.Rank));
        _isRanking = true;
        Orchestrators.Clear();
        var rank = 0;
        foreach (var node in line)
        {
            do
            {
                rank++;
            }
            while (Array.Exists(absent, other => other.Rank == rank));

            node.Rank = rank;
            Orchestrators.Add(node);
        }

        foreach (var host in Hosts)
        {
            host.Update.IsLeading = line.Exists(node => node.HostId == host.Saved.Id);
        }

        _isRanking = false;
    }

    /// <summary>Applies the access explicitly selected when adding a hosted job profile.</summary>
    /// <param name="setup">A worker-only profile with no orchestrator rank.</param>
    private void RegisterHostedWorker(NodeSetup setup)
    {
        var others = Array.FindAll(_settings.Nodes, item => item.HostId != setup.HostId || item.InstallationId != setup.InstallationId);
        Change(known => known with { Nodes = [.. others, setup] });
    }

    /// <summary>Remembers how the grid uses the nodes. Nodes of hosts that are offline are kept.</summary>
    private void SaveNodes()
    {
        var nodes = ListNodes().ConvertAll(static node => node.ToSetup());
        foreach (var node in _settings.Nodes)
        {
            if (!nodes.Exists(item => item.HostId == node.HostId && item.InstallationId == node.InstallationId))
            {
                nodes.Add(node);
            }
        }

        Change(known => known with { Nodes = [.. nodes] });
    }

    /// <summary>Shows who will work on the next task.</summary>
    private void ShowTeam()
    {
        var leaders = new List<string>();
        foreach (var node in Orchestrators)
        {
            leaders.Add($"{node.Name} on {FindHost(node.HostId)?.Name}");
        }

        var workers = ListWorkers().Length;
        Team = leaders.Count == 0
            ? "No orchestrator yet"
            : $"{(Projects.Selected.IsNone ? string.Empty : $"In {Projects.Selected.Name}. ")}Led by {string.Join(", then ", leaders)}. {workers} node{(workers == 1 ? string.Empty : "s")} can help.";
    }

    /// <summary>Introduces the hosts to each other.</summary>
    private void ShareGrid()
    {
        foreach (var target in Hosts)
        {
            var hosts = new List<GridHost>();
            foreach (var host in Hosts)
            {
                hosts.Add(host.DescribeFor(target));
            }

            _ = target.Link.SetGrid(GridPlanner.CreateFor(target.Saved.Id, hosts, _settings.Seed));
        }
    }

    /// <summary>Gives each scheduled task to the host of the first orchestrator that can lead it. The host starts it also while this program is closed.</summary>
    private void ShareSchedule()
    {
        Schedule.ShowDuties();
        DutyTitle = FindDuty(new(Guid.Empty, string.Empty, ScheduleRepeat.Once, default)) is { } first
            ? $"{first.Name} runs scheduled and unfinished tasks"
            : "No computer runs scheduled and unfinished tasks yet";
        var orchestrators = new List<NodeProfile>();
        foreach (var node in Orchestrators)
        {
            orchestrators.Add(node.ToProfile());
        }

        foreach (var host in Hosts)
        {
            var tasks = Array.FindAll(_settings.Schedule, task => FindDuty(task) == host);
            var projects = Array.FindAll(_settings.Projects, project => Array.Exists(tasks, task => task.ProjectId == project.Id));
            host.Share(tasks.Length == 0
                ? new([], [], [], [], Guid.Empty, string.Empty)
                : new(tasks, [.. orchestrators], ListWorkers(), projects, FindLocalId(), TimeZoneInfo.Local.ToSerializedString()));
        }
    }

    /// <summary>Tells the hosts what comes after the tasks they lead, so that they go on also while this program is closed.</summary>
    private void ShareQueues()
    {
        foreach (var thread in Threads)
        {
            if (FindHost(thread.HostId)?.Link is { KeepsAgenda: true } link && thread.Queue.CreateChange() is { } change)
            {
                link.SetQueue(change);
            }
        }
    }

    /// <summary>Creates independent sidebar preferences for this Master.</summary>
    /// <param name="settings">Saved panel state.</param>
    /// <returns>Task and detail panels.</returns>
    private (PanelViewModel Left, PanelViewModel Right) CreatePanels(MasterSettings settings)
    {
        var left = new PanelViewModel(
            settings.IsPanelPinned,
            pinned => Change(known => known with { IsPanelPinned = pinned }),
            settings.PanelWidth,
            width => Change(known => known with { PanelWidth = width }));
        var right = new PanelViewModel(
            settings.IsRightPanelPinned,
            pinned => Change(known => known with { IsRightPanelPinned = pinned }),
            settings.RightPanelWidth,
            width => Change(known => known with { RightPanelWidth = width }));
        return (left, right);
    }
}
