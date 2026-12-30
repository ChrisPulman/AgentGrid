// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>A conversation with a direct link to its latest relevant lane.</summary>
/// <param name="owner">The inbox.</param>
/// <param name="thread">The retained conversation.</param>
internal sealed class InboxRow(InboxViewModel owner, ThreadViewModel thread) : ViewModel
{
    /// <summary>The uncommitted move target, independent of display-name changes.</summary>
    private Guid? _destination;

    /// <summary>Gets the conversation title.</summary>
    public string Title => thread.Title;

    /// <summary>Gets the display group and event source.</summary>
    public string Detail => $"{Project} · {Host} · {Agent}";

    /// <summary>Gets the latest event time in the user's local time zone.</summary>
    public string When => State.Updated == default ? string.Empty : State.Updated.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Gets the current phase of the source lane.</summary>
    public string Status => Lane.PhaseText;

    /// <summary>Gets the event description without copying private agent reasoning.</summary>
    public string EventText => Pending?.Title ?? Description;

    /// <summary>Gets whether the user has an outstanding question.</summary>
    public bool NeedsApproval => thread.Approvals.Count > 0;

    /// <summary>Gets the kind of response needed for the current question.</summary>
    public string ActionLabel => thread.Questions.Current?.IsQuestion == true ? "Question for you" : "Approval required";

    /// <summary>Gets whether the event is unread.</summary>
    public bool Unread => State.Unread;

    /// <summary>Gets valid local organisation targets.</summary>
    public string[] Destinations => owner.Destinations;

    /// <summary>Gets or sets the user's pending move.</summary>
    public string Destination
    {
        get => _destination is { } id ? owner.GroupName(id) : Project;
        set
        {
            if (owner.Resolve(value) is { } id)
            {
                _ = Set(ref _destination, id);
            }
        }
    }

    /// <summary>Gets or sets whether the controls stay open across refreshes.</summary>
    public bool IsExpanded { get => thread.InboxExpanded; set => thread.InboxExpanded = value; }

    /// <summary>Gets the active organisation labels.</summary>
    public string Flags => DescribeFlags();

    /// <summary>Gets the next pin action.</summary>
    public string PinLabel => State.Pinned ? "Unpin" : "Pin";

    /// <summary>Gets the next snooze action.</summary>
    public string SnoozeLabel => Snoozed ? "Wake now" : "Snooze 1 hour";

    /// <summary>Gets the next settle action.</summary>
    public string SettleLabel => State.Settled ? "Reopen" : "Settle";

    /// <summary>Gets the next archive action.</summary>
    public string ArchiveLabel => State.Archived ? "Unarchive" : "Archive";

    /// <summary>Gets the next read action.</summary>
    public string ReadLabel => Unread ? "Mark read" : "Mark unread";

    /// <summary>Gets the next mute action.</summary>
    public string MuteLabel => Muted ? "Unmute workspace" : "Mute workspace";

    /// <summary>Gets the source computer.</summary>
    internal string Host => Lane.Computer.Length > 0 ? Lane.Computer : owner.Computer(thread.HostId);

    /// <summary>Gets the current project grouping.</summary>
    internal string Project => owner.GroupName(State.Group ?? Workspace);

    /// <summary>Gets the installation responsible for the event.</summary>
    internal string Agent => Lane == thread.Main ? thread.Leader?.Name ?? Lane.Node : Lane.Node;

    /// <summary>Gets the durable organisation state.</summary>
    internal InboxState State => thread.Triage;

    /// <summary>Gets whether a task needs intervention.</summary>
    internal bool Attention => NeedsApproval || thread.Main.IsPaused || thread.Main.Phase == RunPhase.Failed;

    /// <summary>Gets whether the task has a pending wake time.</summary>
    internal bool Snoozed => State.WakeAt > owner.Now;

    /// <summary>Gets whether the original workspace is muted.</summary>
    internal bool Muted => owner.IsMuted(Workspace);

    /// <summary>Gets the latest public activity label.</summary>
    private string Description => Lane.Phase switch
    {
        RunPhase.Completed => $"{Lane.Title} finished. Open the task to review the result.",
        RunPhase.Failed => $"{Lane.Title} stopped with an error. Open the task for details.",
        RunPhase.Cancelled => $"{Lane.Title} was stopped.",
        _ => Lane.Latest.Length > 0 ? Lane.Latest : Lane.Title,
    };

    /// <summary>Gets the true execution workspace.</summary>
    private Guid Workspace => thread.Project?.Id ?? Guid.Empty;

    /// <summary>Gets the pending approval lane or the latest event's lane.</summary>
    private LaneViewModel Lane => Pending?.Lane ?? FindLane();

    /// <summary>Gets the displayed approval while earlier answers wait for the rest of the deck.</summary>
    private ApprovalViewModel? Pending => NeedsApproval ? thread.Questions.Current?.Approval ?? thread.Approvals[0] : null;

    /// <summary>Updates the existing controls without replacing a pending group selection.</summary>
    internal void Refresh()
    {
        if (_destination is { } id && !owner.HasGroup(id))
        {
            _destination = null;
        }

        Raise(string.Empty);
    }

    /// <summary>Opens the original task at its event lane.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Open() => owner.Open(thread, Lane);

    /// <summary>Changes the pin state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void TogglePin() => owner.Update(thread, State with { Pinned = !State.Pinned });

    /// <summary>Changes the snooze state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleSnooze() => owner.Update(thread, State with { WakeAt = Snoozed ? default : owner.Now.AddHours(1) });

    /// <summary>Changes the settled state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleSettled() => owner.Update(thread, State with { Settled = !State.Settled, Unread = State.Settled && Unread });

    /// <summary>Changes the archive state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleArchive() => owner.Update(thread, State with { Archived = !State.Archived });

    /// <summary>Changes the read state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleRead() => owner.Update(thread, State with { Unread = !Unread });

    /// <summary>Changes notifications for the original project.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ToggleMute() => owner.ToggleMute(Workspace);

    /// <summary>Changes only the visible grouping of this task.</summary>
    internal void Move()
    {
        if (owner.Resolve(Destination) is not { } group)
        {
            return;
        }

        _destination = null;
        owner.Update(thread, State with { Group = group == Workspace ? null : group });
    }

    /// <summary>Locates the most recent event still retained by the conversation.</summary>
    /// <returns>The event lane or the leader after a new turn.</returns>
    private LaneViewModel FindLane()
    {
        foreach (var lane in thread.Lanes)
        {
            if (lane.Key == State.Lane)
            {
                return lane;
            }
        }

        return thread.Main;
    }

    /// <summary>Formats active organisation labels.</summary>
    /// <returns>The labels for this task.</returns>
    private string DescribeFlags()
    {
        var flags = new List<string>();
        if (State.Pinned)
        {
            flags.Add("Pinned");
        }

        if (Unread)
        {
            flags.Add("Unread");
        }

        if (Snoozed)
        {
            flags.Add($"Snoozed until {State.WakeAt.ToLocalTime():t}");
        }

        if (State.Settled)
        {
            flags.Add("Settled");
        }

        if (State.Archived)
        {
            flags.Add("Archived");
        }

        if (Muted)
        {
            flags.Add("Muted");
        }

        return string.Join(" · ", flags);
    }
}
