// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Cross-project activity, with explicit local organisation and mandatory approval visibility.</summary>
internal sealed class InboxViewModel : ViewModel
{
    /// <summary>Removes a dimension filter.</summary>
    private const string All = "All";

    /// <summary>The active inbox.</summary>
    private const string Active = "Inbox";

    /// <summary>The connected Master.</summary>
    private readonly MainViewModel _main;

    /// <summary>Saves the existing conversation records.</summary>
    private readonly Action _save;

    /// <summary>Original workspaces with routine notifications disabled.</summary>
    private readonly HashSet<Guid> _muted;

    /// <summary>Stable project identities behind the grouping labels.</summary>
    private readonly Dictionary<Guid, string> _groups = [];

    /// <summary>Retains controls and unsaved choices for the lifetime of a conversation.</summary>
    private readonly ConditionalWeakTable<ThreadViewModel, InboxRow> _entries = new();

    /// <summary>Refreshes the list when snoozes expire.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>Supplies a testable clock for local snooze deadlines.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Whether the current host frame changed a row.</summary>
    private bool _dirty;

    /// <summary>The next snooze expiry.</summary>
    private DateTimeOffset _wake;

    /// <summary>Initializes a new instance of the <see cref="InboxViewModel"/> class.</summary>
    /// <param name="main">The connected Master.</param>
    /// <param name="muted">The previously muted project identifiers.</param>
    /// <param name="save">Saves conversation metadata.</param>
    /// <param name="clock">An optional clock for wake deadlines.</param>
    internal InboxViewModel(MainViewModel main, Guid[] muted, Action save, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _main = main;
        _save = save;
        _muted = [.. muted];
        _timer.Tick += (_, _) =>
        {
            if (_wake <= Now)
            {
                Refresh();
            }
        };
    }

    /// <summary>Gets whether the workspace is showing the inbox.</summary>
    public bool IsOpen { get; private set => Set(ref field, value); }

    /// <summary>Gets the side panel label.</summary>
    public string Label { get; private set => Set(ref field, value); } = "Activity inbox";

    /// <summary>Gets the result count and number of urgent tasks.</summary>
    public string Summary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the selected filters have no matches.</summary>
    public bool IsEmpty => Rows.Length == 0;

    /// <summary>Gets the visible conversations.</summary>
    public InboxRow[] Rows { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets available attention filters.</summary>
    public string[] States { get; } = [Active, All, "Needs attention", "Unread", "Pinned", "Snoozed", "Settled", "Archived", "Muted"];

    /// <summary>Gets available host filters.</summary>
    public string[] Hosts { get; private set => Set(ref field, value); } = [All];

    /// <summary>Gets available project filters.</summary>
    public string[] Projects { get; private set => Set(ref field, value); } = [All];

    /// <summary>Gets available agent filters.</summary>
    public string[] Agents { get; private set => Set(ref field, value); } = [All];

    /// <summary>Gets or sets the host filter.</summary>
    public string Host
    {
        get;
        set
        {
            if (!string.IsNullOrEmpty(value) && Set(ref field, value))
            {
                Refresh();
            }
        }
    } = All;

    /// <summary>Gets or sets the project filter.</summary>
    public string Project
    {
        get;
        set
        {
            if (!string.IsNullOrEmpty(value) && Set(ref field, value))
            {
                Refresh();
            }
        }
    } = All;

    /// <summary>Gets or sets the agent filter.</summary>
    public string Agent
    {
        get;
        set
        {
            if (!string.IsNullOrEmpty(value) && Set(ref field, value))
            {
                Refresh();
            }
        }
    } = All;

    /// <summary>Gets or sets the state filter.</summary>
    public string State
    {
        get;
        set
        {
            if (!string.IsNullOrEmpty(value) && Set(ref field, value))
            {
                Refresh();
            }
        }
    } = Active;

    /// <summary>Gets the current instant used for notification decisions.</summary>
    internal DateTimeOffset Now => _clock.GetUtcNow();

    /// <summary>Gets destinations for moving an inbox item.</summary>
    internal string[] Destinations { get; private set; } = [];

    /// <summary>Displays the current activity.</summary>
    internal void Show()
    {
        _main.Panel.Fold();
        IsOpen = true;
        Refresh();
        _timer.Start();
    }

    /// <summary>Returns to the previously selected conversation.</summary>
    internal void Close()
    {
        IsOpen = false;
        _timer.Stop();
    }

    /// <summary>Returns to the current inbox without project or provider filters.</summary>
    internal void Reset()
    {
        Host = All;
        Project = All;
        Agent = All;
        State = Active;
    }

    /// <summary>Resolves a host label.</summary>
    /// <param name="id">The host identifier.</param>
    /// <returns>The saved label.</returns>
    internal string Computer(Guid id)
    {
        foreach (var host in _main.Hosts)
        {
            if (host.Saved.Id == id)
            {
                return host.Name;
            }
        }

        return $"Offline · {id:N}";
    }

    /// <summary>Looks up a displayed workspace.</summary>
    /// <param name="id">The project identifier.</param>
    /// <returns>The workspace label.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string GroupName(Guid id) => _groups.GetValueOrDefault(id, "Removed project");

    /// <summary>Checks whether a pending move still has a destination.</summary>
    /// <param name="id">The project identity.</param>
    /// <returns>Whether the destination still exists.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool HasGroup(Guid id) => _groups.ContainsKey(id);

    /// <summary>Resolves an exact grouping destination.</summary>
    /// <param name="name">The destination label.</param>
    /// <returns>The immutable project identifier if available.</returns>
    internal Guid? Resolve(string name)
    {
        foreach (var pair in _groups)
        {
            if (pair.Value == name)
            {
                return pair.Key;
            }
        }

        return null;
    }

    /// <summary>Checks workspace notification preferences.</summary>
    /// <param name="workspace">The original task project.</param>
    /// <returns>Whether ordinary notifications are muted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsMuted(Guid workspace) => _muted.Contains(workspace);

    /// <summary>Changes routine notification delivery across a project.</summary>
    /// <param name="workspace">The original task project.</param>
    internal void ToggleMute(Guid workspace)
    {
        if (!_muted.Remove(workspace))
        {
            _ = _muted.Add(workspace);
        }

        _main.Change(settings => settings with { MutedWorkspaces = [.. _muted] });
        Refresh();
    }

    /// <summary>Checks whether the event should be quiet.</summary>
    /// <param name="thread">The current conversation.</param>
    /// <returns>Whether to suppress routine notifications.</returns>
    internal bool IsQuiet(ThreadViewModel thread) =>
        IsMuted(thread.Project?.Id ?? Guid.Empty) || thread.Triage.Archived || thread.Triage.WakeAt > Now;

    /// <summary>Records a new turn without resetting the user's project grouping.</summary>
    /// <param name="thread">The current conversation.</param>
    internal void Begin(ThreadViewModel thread)
    {
        thread.Triage = thread.Triage with { Updated = Now, Lane = thread.Main.Key, Settled = false };
        Refresh();
    }

    /// <summary>Tracks meaningful source events without copying transcripts or tools.</summary>
    /// <param name="thread">The event's conversation.</param>
    /// <param name="item">The incoming host event.</param>
    internal void Track(ThreadViewModel thread, in FeedEvent item)
    {
        if (item.Lane.RunId != thread.TaskId || item.Kind is not (FeedKind.Approval or FeedKind.Resolved or FeedKind.Phase or FeedKind.Lane))
        {
            return;
        }

        var seen = !IsOpen && _main.Selected == thread && !_main.Settings.IsOpen && _main.Attention.Notifier?.IsWatched == true;
        thread.Triage = thread.Triage with { Updated = Now, Lane = item.Lane, Unread = !seen, Settled = false };
        _dirty = true;
    }

    /// <summary>Refreshes affected rows once per host event batch.</summary>
    internal void Flush()
    {
        if (_dirty)
        {
            Refresh();
        }
    }

    /// <summary>Saves explicit user actions immediately.</summary>
    /// <param name="thread">The affected conversation.</param>
    /// <param name="state">The updated state.</param>
    internal void Update(ThreadViewModel thread, InboxState state)
    {
        thread.Triage = state;
        _save();
        Refresh();
    }

    /// <summary>Marks a visited task as read.</summary>
    /// <param name="thread">The conversation being opened.</param>
    internal void Visit(ThreadViewModel thread)
    {
        Close();
        if (thread.Approvals.Count > 0 && !_main.Composer.HasDraft)
        {
            thread.SelectOrchestrator();
        }

        if (thread.Triage.Unread)
        {
            Update(thread, thread.Triage with { Unread = false });
        }
    }

    /// <summary>Opens pending requests in the orchestrator conversation.</summary>
    /// <param name="thread">The originating task.</param>
    internal void OpenNotice(ThreadViewModel thread)
    {
        if (thread.Approvals.Count > 0)
        {
            Open(thread, thread.Main);
            return;
        }

        _main.Open(thread);
    }

    /// <summary>Jumps to the exact agent lane or approval.</summary>
    /// <param name="thread">The source conversation.</param>
    /// <param name="lane">The source lane.</param>
    internal void Open(ThreadViewModel thread, LaneViewModel lane)
    {
        if (thread.Branching.Comparison.IsOpen)
        {
            thread.Branching.Comparison.Toggle();
        }

        thread.Branching.IsOpen = false;
        _main.Open(thread);
        if (thread.Approvals.Count == 0)
        {
            thread.SelectedLane = lane;
        }
    }

    /// <summary>Builds the filter choices, approval count and ordered visible items.</summary>
    internal void Refresh()
    {
        _dirty = false;
        _wake = DateTimeOffset.MaxValue;
        var approvals = 0;
        var unread = 0;
        var visible = new List<InboxRow>();
        var hosts = new SortedSet<string>(StringComparer.Ordinal);
        var agents = new SortedSet<string>(StringComparer.Ordinal);
        if (IsOpen)
        {
            ListGroups();
        }

        foreach (var thread in _main.Threads)
        {
            var state = thread.Triage;
            if (thread.Approvals.Count > 0)
            {
                approvals++;
            }

            if (state.Unread && !state.Archived)
            {
                unread++;
            }

            if (!IsOpen)
            {
                continue;
            }

            var row = Entry(thread);
            _ = hosts.Add(row.Host);
            _ = agents.Add(row.Agent);
            NoteWake(state.WakeAt);

            if (row.NeedsApproval || Matches(row))
            {
                visible.Add(row);
            }
        }

        ShowCounts(approvals, unread, visible.Count);
        if (IsOpen)
        {
            ShowResults(visible, hosts, agents);
        }
    }

    /// <summary>Orders approvals first, then pinned items and recent changes.</summary>
    /// <param name="left">The first task.</param>
    /// <param name="right">The second task.</param>
    /// <returns>The ordering.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Compare(InboxRow left, InboxRow right) =>
        (right.NeedsApproval, right.State.Pinned, right.State.Updated).CompareTo((left.NeedsApproval, left.State.Pinned, left.State.Updated));

    /// <summary>Gets the existing conversation row or starts tracking its question deck.</summary>
    /// <param name="thread">The retained conversation.</param>
    /// <returns>The stable row.</returns>
    private InboxRow Entry(ThreadViewModel thread)
    {
        if (_entries.TryGetValue(thread, out var row))
        {
            row.Refresh();
            return row;
        }

        row = new(this, thread);
        _entries.Add(thread, row);
        thread.Questions.PropertyChanged += OnQuestionChanged;
        return row;
    }

    /// <summary>Updates a visible inbox when a desktop reply advances a partially answered deck.</summary>
    /// <param name="sender">The question deck.</param>
    /// <param name="args">The changed property.</param>
    private void OnQuestionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!IsOpen || args.PropertyName != nameof(QuestionDeckViewModel.Current))
        {
            return;
        }

        _dirty = true;
        Dispatcher.UIThread.Post(Flush);
    }

    /// <summary>Records the earliest future snooze deadline.</summary>
    /// <param name="deadline">The task's wake time.</param>
    private void NoteWake(DateTimeOffset deadline)
    {
        if (deadline > Now && deadline < _wake)
        {
            _wake = deadline;
        }
    }

    /// <summary>Builds stable project labels, keeping similarly named checkouts distinct.</summary>
    private void ListGroups()
    {
        _groups.Clear();
        _groups.Add(Guid.Empty, "No project");
        foreach (var project in _main.Projects.Items)
        {
            AddGroup(project.Info);
        }

        foreach (var thread in _main.Threads)
        {
            if (thread.Project is { } project)
            {
                AddGroup(project);
            }
        }

        string[] destinations = [.. _groups.Values];
        if (!Destinations.AsSpan().SequenceEqual(destinations))
        {
            Destinations = destinations;
        }
    }

    /// <summary>Registers a task's execution project.</summary>
    /// <param name="project">The original project.</param>
    private void AddGroup(ProjectInfo project)
    {
        if (_groups.ContainsKey(project.Id))
        {
            return;
        }

        var label = project.Name;
        _groups.Add(project.Id, label == All || _groups.ContainsValue(label) ? $"{label} · {project.Id:N}" : label);
    }

    /// <summary>Updates the accessible badges.</summary>
    /// <param name="approvals">The tasks requiring action.</param>
    /// <param name="unread">Unread conversations.</param>
    /// <param name="count">The filtered result count.</param>
    private void ShowCounts(int approvals, int unread, int count)
    {
        var badge = approvals > 0 ? $"{approvals} pending" : $"{unread} unread";
        Label = approvals + unread == 0 ? "Activity inbox" : $"Activity inbox · {badge}";
        Summary = $"{count} shown · {unread} unread · {approvals} awaiting your input";
    }

    /// <summary>Publishes the current choices before the filtered results.</summary>
    /// <param name="visible">The matching conversations.</param>
    /// <param name="hosts">The source computers.</param>
    /// <param name="agents">The source agents.</param>
    private void ShowResults(List<InboxRow> visible, SortedSet<string> hosts, SortedSet<string> agents)
    {
        if (Host != All)
        {
            _ = hosts.Add(Host);
        }

        if (Agent != All)
        {
            _ = agents.Add(Agent);
        }

        string[] computers = [All, .. hosts];
        string[] providers = [All, .. agents];
        string[] groups = Project == All || Destinations.AsSpan().Contains(Project) ? [All, .. Destinations] : [All, .. Destinations, Project];
        if (!Hosts.AsSpan().SequenceEqual(computers))
        {
            Hosts = computers;
            Raise(nameof(Host));
        }

        if (!Agents.AsSpan().SequenceEqual(providers))
        {
            Agents = providers;
            Raise(nameof(Agent));
        }

        if (!Projects.AsSpan().SequenceEqual(groups))
        {
            Projects = groups;
            Raise(nameof(Project));
        }

        visible.Sort(Compare);
        if (Rows.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(visible)))
        {
            return;
        }

        Rows = [.. visible];
        Raise(nameof(IsEmpty));
    }

    /// <summary>Applies the current filters to ordinary tasks.</summary>
    /// <param name="row">The task.</param>
    /// <returns>Whether the row is visible.</returns>
    private bool Matches(InboxRow row) =>
        (Host == All || Host == row.Host) && (Project == All || Project == row.Project) && (Agent == All || Agent == row.Agent) && MatchesState(row);

    /// <summary>Checks the selected attention filter.</summary>
    /// <param name="row">The activity row.</param>
    /// <returns>Whether its state matches.</returns>
    private bool MatchesState(InboxRow row) => State switch
    {
        Active => !row.State.Archived && !row.State.Settled && !row.Snoozed,
        "Needs attention" => row.Attention,
        "Unread" => row.Unread,
        "Pinned" => row.State.Pinned,
        "Snoozed" => row.Snoozed,
        "Settled" => row.State.Settled,
        "Archived" => row.State.Archived,
        "Muted" => row.Muted,
        _ => true,
    };
}
