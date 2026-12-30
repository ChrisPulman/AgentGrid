// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a conversation with the grid. Each request of the user is one task.</summary>
internal sealed partial class ThreadViewModel : ViewModel
{
    /// <summary>The name of the orchestrator's part.</summary>
    private const string MainTitle = "Orchestrator";

    /// <summary>The most characters of a title.</summary>
    private const int TitleLength = 80;

    /// <summary>The parts of the current and earlier tasks.</summary>
    private readonly Dictionary<LaneKey, LaneViewModel> _lanes = [];

    /// <summary>Sends answers to an agent.</summary>
    private readonly Action<ThreadViewModel, ApprovalViewModel> _answer;

    /// <summary>Does what the user chooses for the queue.</summary>
    private readonly IQueueOwner _owner;

    /// <summary>The tasks of this conversation.</summary>
    private readonly List<Guid> _taskIds = [];

    /// <summary>The queued and scheduled tasks that this conversation has carried out.</summary>
    private readonly HashSet<Guid> _orders = [];

    /// <summary>The durable display operations.</summary>
    private readonly List<SavedConversationEntry> _entries = [];

    /// <summary>Initializes a new instance of the <see cref="ThreadViewModel"/> class.</summary>
    /// <param name="summary">The first task.</param>
    /// <param name="hostId">The host that leads it.</param>
    /// <param name="answer">Sends an answer to an agent.</param>
    /// <param name="owner">Does what the user chooses for the queue.</param>
    public ThreadViewModel(RunSummary summary, Guid hostId, Action<ThreadViewModel, ApprovalViewModel> answer, IQueueOwner owner)
    {
        _owner = owner;
        _answer = answer;
        Title = Shorten(summary.Prompt);
        Main = new(new(summary.RunId, 0), new(MainTitle, MainTitle, string.Empty, string.Empty, string.Empty));
        SelectedLane = Main;
        Lanes = [Main];
        Main.PropertyChanged += OnMainChanged;
        Approvals.CollectionChanged += (_, _) => ShowState();
        Begin(summary, hostId);
    }

    /// <summary>Gets the title: the name that the user gave it, or the first line of the first request.</summary>
    public string Title { get; private set => Set(ref field, value); }

    /// <summary>Gets the name that the user gave it, or an empty string.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the user writes another name.</summary>
    public bool IsRenaming { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the name that the user writes.</summary>
    public string Draft { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets the tasks of this conversation, the newest last.</summary>
    public IReadOnlyList<Guid> TaskIds => _taskIds;

    /// <summary>Gets what comes after the task.</summary>
    public TaskQueueViewModel Queue => field ??= new(this, _owner);

    /// <summary>Gets the orchestrator's part.</summary>
    public LaneViewModel Main { get; }

    /// <summary>Gets or sets local organisation and the most recent inbox event.</summary>
    public InboxState Triage { get; set; } = new();

    /// <summary>Gets or sets whether the inbox controls are expanded in this window.</summary>
    public bool InboxExpanded { get; set; }

    /// <summary>Gets the orchestrator's part followed by the sub-tasks.</summary>
    public ObservableCollection<LaneViewModel> Lanes { get; }

    /// <summary>Gets the open questions.</summary>
    public ObservableCollection<ApprovalViewModel> Approvals { get; } = [];

    /// <summary>Gets the open questions as the user sees them.</summary>
    public QuestionDeckViewModel Questions => field ??= new(approval => _answer(this, approval), FollowQuestion);

    /// <summary>Gets or sets the part that is shown. A list that changes its order has none for a moment, which is not the user's choice.</summary>
    public LaneViewModel? SelectedLane
    {
        get;
        set
        {
            if (value is null || !Set(ref field, value))
            {
                return;
            }

            WorkerContext = IsCurrentWorker(value) ? value : null;
            RefreshContext();
        }
    }

    /// <summary>Gets the color of its state. A pause takes precedence over an open question.</summary>
    public Tone Tone => Approvals.Count > 0 && !IsPausing && !CanResume ? Tone.Warning : Main.Tone;

    /// <summary>Gets its state in words.</summary>
    public string StateText => Approvals.Count > 0 && !IsPausing && !CanResume ? "Needs you" : Main.PhaseText;

    /// <summary>Gets a value indicating whether the grid works on it.</summary>
    public bool IsActive => !Main.Phase.IsFinished;

    /// <summary>Gets a value indicating whether the task can be paused.</summary>
    public bool CanPause => IsActive && Main.Phase is not (RunPhase.Pausing or RunPhase.Paused);

    /// <summary>Gets a value indicating whether the task can be resumed.</summary>
    public bool CanResume => Main.Phase == RunPhase.Paused;

    /// <summary>Gets a value indicating whether the task is waiting to pause.</summary>
    public bool IsPausing => Main.Phase == RunPhase.Pausing;

    /// <summary>Gets the current task.</summary>
    public Guid TaskId { get; private set; }

    /// <summary>Gets the host that leads the task.</summary>
    public Guid HostId { get; private set; }

    /// <summary>Gets how often the task has changed hosts.</summary>
    public int Epoch { get; private set; }

    /// <summary>Gets or sets which record of the task's events is shown.</summary>
    public Guid LogId { get; set; }

    /// <summary>Gets a value indicating whether the host has told something about the task.</summary>
    public bool IsConfirmed { get; private set; }

    /// <summary>Gets the leader's conversation, or an empty string when a new leader could not continue it.</summary>
    public string Session { get; private set; } = string.Empty;

    /// <summary>Gets the current request.</summary>
    public string Prompt { get; private set; } = string.Empty;

    /// <summary>Gets the project of the task, or <see langword="null"/> when it has none.</summary>
    public ProjectInfo? Project { get; private set; }

    /// <summary>Gets a value indicating whether somebody has said which project the task belongs to, or that it has none.</summary>
    public bool IsProjectKnown { get; private set; }

    /// <summary>Gets or sets the node that was asked to lead.</summary>
    public NodeProfile? Leader { get; set; }

    /// <summary>Gets or sets a value indicating whether the task had ended before this program saw it.</summary>
    public bool IsHistory { get; set; }

    /// <summary>Gets the host-reported route independently of the resumable conversation session.</summary>
    internal LeaderRoute? ReportedRoute { get; private set; }

    /// <summary>Gets or sets the last confirmed device for one run.</summary>
    internal (Guid Run, string Host, string Id)? DeviceChoice { get; set; }

    /// <summary>Gets or sets the original execution constraint for the current run.</summary>
    internal (Guid Run, TaskDevice Device)? DeviceConstraint { get; set; }

    /// <summary>Gets or sets the owner's latest live virtual device preference.</summary>
    internal TaskDevice? ConfirmedDevice { get; set; }

    /// <summary>Gets the active route, falling back to the initiating profile on older hosts.</summary>
    internal LeaderRoute? TitleRoute => ReportedRoute ?? (Leader is { } profile ? LeaderRoute.From(profile) : null);

    /// <summary>Gets or sets whether the latest task opted in to shared memory.</summary>
    internal bool SharedMemory { get; set; }

    /// <summary>Gets or sets whether the latest task permitted cloud recall.</summary>
    internal bool AllowCloudMemory { get; set; }

    /// <summary>Gets or sets the original account and native session identity across Master restarts.</summary>
    internal string ImportKey { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the first reconnect must replay the current request.</summary>
    internal bool NeedsReplay { get; set; }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Title}, {StateText}";

    /// <summary>Restores operations without contacting any host.</summary>
    /// <param name="saved">The retained conversation.</param>
    /// <param name="answer">Sends answers.</param>
    /// <param name="owner">Owns the queue.</param>
    /// <returns>The restored conversation, or null when it has no request.</returns>
    internal static ThreadViewModel? Restore(SavedConversation saved, Action<ThreadViewModel, ApprovalViewModel> answer, IQueueOwner owner)
    {
        ThreadViewModel? thread = null;
        foreach (var entry in saved.Entries)
        {
            if (entry.Summary is { } summary)
            {
                if (thread is null)
                {
                    thread = new(summary, entry.HostId, answer, owner);
                }
                else if (entry.Restarts)
                {
                    thread.Restart(summary, entry.HostId);
                }
                else
                {
                    thread.Begin(summary, entry.HostId);
                }
            }
            else
            {
                thread?.Apply(entry.CreateEvent());
            }
        }

        if (thread is not null)
        {
            thread.IsHistory = saved.IsHistory;
            thread.LogId = saved.LogId;
            thread.Queue.IsReleased = saved.QueueReleased;
            thread.Rename(saved.Name);
            thread.Leader = saved.Leader;
            thread.NeedsReplay = true;
            thread.Origin = saved.Branch;
            thread.Triage = saved.Triage;
            thread.ImportKey = saved.ImportKey;
            thread.SharedMemory = saved.SharedMemory;
            thread.AllowCloudMemory = saved.AllowCloudMemory;
        }

        return thread;
    }

    /// <summary>Captures the conversation independently of mutable inbox buffers.</summary>
    /// <returns>The retained conversation.</returns>
    internal SavedConversation Capture() => new([.. _entries], IsHistory, LogId, Queue.IsReleased, Name, Leader)
    {
        Branch = Origin,
        Triage = Triage,
        ImportKey = ImportKey,
        SharedMemory = SharedMemory,
        AllowCloudMemory = AllowCloudMemory,
    };

    /// <summary>Finds the cursor represented by retained events for the current host log.</summary>
    /// <returns>The applied cursor.</returns>
    internal uint GetLastSequence()
    {
        for (var index = _entries.Count - 1; index >= 0; index--)
        {
            var entry = _entries[index];
            if (entry.Summary is { } summary && summary.RunId == TaskId)
            {
                return 0;
            }

            if (entry.Lane.RunId == TaskId && entry.Sequence != 0)
            {
                return entry.Sequence;
            }
        }

        return 0;
    }

    /// <summary>Starts a task in this conversation.</summary>
    /// <param name="summary">The task.</param>
    /// <param name="hostId">The host that leads it.</param>
    internal void Begin(RunSummary summary, Guid hostId)
    {
        Session = string.Empty;
        Leader = null;
        _entries.Add(new() { Summary = summary, HostId = hostId });
        if (Origin is null && summary.BranchSourceId != Guid.Empty)
        {
            Origin = new(summary.BranchSourceId, summary.BranchSourceId.ToString(), hostId, string.Empty, string.Empty, string.Empty);
        }

        if (TaskId != summary.RunId)
        {
            SharedMemory = false;
            AllowCloudMemory = false;
            DeviceConstraint = null;
            ConfirmedDevice = null;
            DeviceChoice = null;
        }

        (TaskId, HostId, Epoch, Prompt) = (summary.RunId, hostId, summary.Epoch, summary.Prompt);
        (LogId, IsConfirmed) = (Guid.Empty, false);
        var retained = _taskIds.Remove(TaskId);
        _taskIds.Add(TaskId);
        _ = _orders.Add(summary.OrderId);
        ShowProject(summary);
        ApplyRouting(summary);
        var key = new LaneKey(summary.RunId, 0);
        _lanes[key] = Main;
        Main.Begin(key, retained ? null : summary.Prompt);
        SelectedLane = Main;
        Raise(nameof(IsActive));
        RefreshContext();
        Queue.Show();
    }

    /// <summary>Repeats the conversation for a leader that has not seen it.</summary>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string CreateHistory() => CreateBranchHistory(TaskId);

    /// <summary>Checks whether the conversation carries out a queued or scheduled task.</summary>
    /// <param name="orderId">That task.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool CarriesOut(Guid orderId) => _orders.Contains(orderId);

    /// <summary>Lets the user write another name.</summary>
    internal void BeginRename() => (Draft, IsRenaming) = (Title, true);

    /// <summary>Ends the change of the name.</summary>
    /// <param name="isKept">Whether to use what the user wrote.</param>
    /// <returns>Whether the name is another one now.</returns>
    internal bool EndRename(bool isKept)
    {
        var name = Shorten(Draft);
        if (!IsRenaming)
        {
            return false;
        }

        IsRenaming = false;
        if (!isKept || name == Title)
        {
            return false;
        }

        Rename(name);
        return true;
    }

    /// <summary>Gives the conversation a name.</summary>
    /// <param name="name">The name, or an empty string to go back to the first line of the current request.</param>
    internal void Rename(string name)
    {
        Name = name;
        Title = name.Length > 0 ? name : Shorten(Prompt);
    }

    /// <summary>Checks whether a host tells the task from the start: it took the task over, or it was restarted and numbers its events from one again.</summary>
    /// <param name="summary">What the host says about the task.</param>
    /// <param name="hostId">The host.</param>
    /// <returns>Whether what is shown must be replaced.</returns>
    internal bool MustRestart(RunSummary summary, Guid hostId) => TaskId == summary.RunId
        && (HostId == hostId ? LogId != Guid.Empty && LogId != summary.LogId : summary.Epoch > Epoch);

    /// <summary>Takes over what a host says about the task. A host that was updated since can tell the project of an older task.</summary>
    /// <param name="summary">What the host says about the task.</param>
    /// <returns>Whether the project was not known before.</returns>
    internal bool Learn(RunSummary summary)
    {
        RememberSummary(summary);
        ApplyRouting(summary);
        if (IsProjectKnown)
        {
            return false;
        }

        ShowProject(summary);
        return IsProjectKnown;
    }

    /// <summary>Shows the task again from the start, because another host leads it now or its host was restarted. What was said before stays.</summary>
    /// <param name="summary">The task.</param>
    /// <param name="hostId">The host that leads it.</param>
    internal void Restart(RunSummary summary, Guid hostId)
    {
        ClearApprovals();
        SelectedLane = Main;

        Begin(summary, hostId);
        _entries[^1] = _entries[^1] with { Restarts = true };
    }

    /// <summary>Tells the views that the task may have ended.</summary>
    internal void Refresh()
    {
        ClearApprovals();
        Raise(nameof(IsActive));
        RefreshContext();
        Queue.Show();
    }

    /// <summary>Applies an event.</summary>
    /// <param name="item">The event.</param>
    internal void Apply(in FeedEvent item)
    {
        if (item.Kind is FeedKind.Progress or FeedKind.Usage)
        {
            var (kind, key) = (item.Kind, item.Lane);
            _ = _entries.RemoveAll(entry => entry.Summary is null && entry.Kind == kind && entry.Lane == key);
        }

        if (item.Value is RunActivity { Title: RunActivity.TaskUsage })
        {
            var key = item.Lane;
            _ = _entries.RemoveAll(entry => entry.Summary is null && entry.Lane == key && entry.Activity is { Title: RunActivity.TaskUsage });
        }

        _entries.Add(SavedConversationEntry.From(item));
        IsConfirmed = true;
        if (item is { Kind: FeedKind.Lane, Value: LaneInfo info })
        {
            AddLane(item.Lane, info);
        }
        else if (_lanes.TryGetValue(item.Lane, out var lane))
        {
            lane.Apply(item);
            Track(item, lane);
        }
    }

    /// <summary>Makes a title of a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The start of its first line.</returns>
    private static string Shorten(string text)
    {
        var line = text.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        line = end < 0 ? line : line[..end];
        return line.Length > TitleLength ? $"{line[..TitleLength]}…" : line.ToString();
    }

    /// <summary>Keep a deliberate lane choice or a pending message addressed to its original recipient.</summary>
    /// <param name="previous">The previous question's lane.</param>
    /// <param name="next">The next question's lane.</param>
    private void FollowQuestion(LaneViewModel previous, LaneViewModel next)
    {
        if (SelectedLane == previous && _owner is MainViewModel { Inbox.IsOpen: false, Composer.HasDraft: false } main && main.Selected == this)
        {
            SelectedLane = next;
        }
    }

    /// <summary>Retains metadata learned after the original local request.</summary>
    /// <param name="summary">The host's current description.</param>
    private void RememberSummary(RunSummary summary)
    {
        for (var index = _entries.Count - 1; index >= 0; index--)
        {
            if (_entries[index].Summary is not { } known || known.RunId != summary.RunId)
            {
                continue;
            }

            _entries[index] = _entries[index] with { Summary = summary };
            return;
        }
    }

    /// <summary>Shows what has changed at the orchestrator.</summary>
    /// <param name="sender">The orchestrator's part.</param>
    /// <param name="args">What has changed.</param>
    private void OnMainChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(LaneViewModel.Phase))
        {
            Raise(nameof(CanPause));
            Raise(nameof(CanResume));
            Raise(nameof(IsPausing));
            ShowState();
        }
        else if (args.PropertyName is nameof(LaneViewModel.Tone) or nameof(LaneViewModel.PhaseText))
        {
            ShowState();
        }
        else if (args.PropertyName == nameof(LaneViewModel.Node))
        {
            foreach (var approval in Approvals)
            {
                approval.ShowNode();
            }
        }
    }

    /// <summary>Shows who leads the task now. An older host does not say.</summary>
    /// <param name="summary">What the host says about the task.</param>
    private void ApplyRouting(RunSummary summary)
    {
        if (summary.RunId == TaskId && summary.Device is { } device)
        {
            DeviceConstraint = (TaskId, device);
        }

        if (summary.RunId == TaskId && summary.ConfirmedDevice is { } confirmed)
        {
            ConfirmedDevice = confirmed;
        }

        ReportedRoute = summary.Route;
        if (summary.Leader.Length > 0)
        {
            Main.SetNode(summary.Leader);
        }
    }

    /// <summary>Takes over the project of a task. An older host names neither the project nor the leader, so what is known stays.</summary>
    /// <param name="summary">What the host says about the task.</param>
    private void ShowProject(RunSummary summary)
    {
        if (summary.Leader.Length == 0 && summary.Project is null)
        {
            return;
        }

        (Project, IsProjectKnown) = (summary.Project, true);
    }

    /// <summary>Tells the views that the state may be another one.</summary>
    private void ShowState()
    {
        Raise(nameof(Tone));
        Raise(nameof(StateText));
    }

    /// <summary>Adds a sub-task.</summary>
    /// <param name="key">Its part of the task.</param>
    /// <param name="info">Who works on what.</param>
    private void AddLane(LaneKey key, LaneInfo info)
    {
        var lane = new LaneViewModel(key, info) { ControlChild = Main.ControlChild };
        lane.Begin(key, info.Prompt);
        _lanes[key] = lane;
        Lanes.Add(lane);
        Place(lane);
    }

    /// <summary>Puts the card of a sub-task behind the others of its group. The orchestrator stays first.</summary>
    /// <param name="lane">The sub-task.</param>
    private void Place(LaneViewModel lane)
    {
        var place = Lanes.IndexOf(lane);
        if (place <= 0 || IsInOrder(place))
        {
            return;
        }

        var target = 1;
        foreach (var other in Lanes)
        {
            target += other != Main && other != lane && other.Group <= lane.Group ? 1 : 0;
        }

        Lanes.Move(place, target);
        Raise(nameof(SelectedLane));
    }

    /// <summary>Checks whether a card stands between the right ones.</summary>
    /// <param name="place">Its place.</param>
    /// <returns>Whether it does.</returns>
    private bool IsInOrder(int place) =>
        (place == 1 || Lanes[place - 1].Group <= Lanes[place].Group)
        && (place == Lanes.Count - 1 || Lanes[place + 1].Group >= Lanes[place].Group);

    /// <summary>Forgets every open question.</summary>
    private void ClearApprovals()
    {
        Approvals.Clear();
        Questions.Clear();
    }

    /// <summary>Retires only unfinished cards of a task whose host has lost its record.</summary>
    /// <param name="item">The latest phase event.</param>
    private void CheckLostWorkers(in FeedEvent item)
    {
        if (item.Lane.Lane != 0 || item.Value is not PhaseChange { Phase: RunPhase.Failed, Failure: RunFailure.Unreachable } change)
        {
            return;
        }

        foreach (var worker in _lanes.Values)
        {
            if (worker == Main || worker.Key.RunId != item.Lane.RunId || worker.Phase.IsFinished)
            {
                continue;
            }

            worker.Lose(change.Message);
            RemoveApprovals(worker, 0);
            Place(worker);
        }
    }

    /// <summary>Discards the old session but retains a replacement route already announced by the host.</summary>
    private void ChangeLeader()
    {
        if (Leader is { } old && ReportedRoute == LeaderRoute.From(old))
        {
            ReportedRoute = null;
        }

        (Leader, Session) = (null, string.Empty);
    }

    /// <summary>Follows what concerns the whole task.</summary>
    /// <param name="item">The event.</param>
    /// <param name="lane">The part it belongs to.</param>
    private void Track(in FeedEvent item, LaneViewModel lane)
    {
        switch (item.Kind)
        {
            case FeedKind.Phase:
                {
                    CheckLostWorkers(item);
                    Raise(nameof(IsActive));
                    RefreshContext();
                    Queue.Show();
                    Place(lane);
                    if (lane.Phase.IsFinished)
                    {
                        RemoveApprovals(lane, 0);
                    }

                    break;
                }

            case FeedKind.Session when lane == Main && item.Lane.RunId == TaskId && item.HostId == HostId:
                {
                    Session = (string)item.Value!;
                    break;
                }

            case FeedKind.Activity when lane == Main && item.Lane.RunId == TaskId && item.HostId == HostId && item.Value is RunActivity { Title: "New orchestrator" }:
                {
                    ChangeLeader();
                    break;
                }

            case FeedKind.Approval:
                {
                    var approval = new ApprovalViewModel(lane, item.Number, (RunQuestion)item.Value!) { ProjectId = Project?.Id ?? Guid.Empty };
                    Approvals.Add(approval);
                    Questions.Add(approval);
                    break;
                }

            case FeedKind.Resolved:
                {
                    RemoveApprovals(lane, item.Number);
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Removes questions that need no answer any more.</summary>
    /// <param name="lane">The part that asked.</param>
    /// <param name="number">The question, or zero for all.</param>
    private void RemoveApprovals(LaneViewModel lane, int number)
    {
        for (var index = Approvals.Count - 1; index >= 0; index--)
        {
            var approval = Approvals[index];
            if (approval.Lane != lane || (number != 0 && approval.Number != number))
            {
                continue;
            }

            Approvals.RemoveAt(index);
            Questions.Remove(approval);
        }
    }
}
