// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a conversation with the grid. Each request of the user is one task.</summary>
internal sealed class ThreadViewModel : ViewModel
{
    /// <summary>The name of the orchestrator's part.</summary>
    private const string MainTitle = "Orchestrator";

    /// <summary>The most characters of a title.</summary>
    private const int TitleLength = 80;

    /// <summary>The parts of the current and earlier tasks.</summary>
    private readonly Dictionary<LaneKey, LaneViewModel> _lanes = [];

    /// <summary>Sends an answer to an agent.</summary>
    private readonly Action<ThreadViewModel, ApprovalViewModel, bool> _answer;

    /// <summary>Initializes a new instance of the <see cref="ThreadViewModel"/> class.</summary>
    /// <param name="summary">The first task.</param>
    /// <param name="hostId">The host that leads it.</param>
    /// <param name="answer">Sends an answer to an agent.</param>
    public ThreadViewModel(RunSummary summary, Guid hostId, Action<ThreadViewModel, ApprovalViewModel, bool> answer)
    {
        _answer = answer;
        var line = summary.Prompt.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        line = end < 0 ? line : line[..end];
        Title = line.Length > TitleLength ? $"{line[..TitleLength]}…" : line.ToString();
        Main = new(new(summary.RunId, 0), new(MainTitle, MainTitle, string.Empty, string.Empty, string.Empty));
        SelectedLane = Main;
        Lanes = [Main];
        Begin(summary, hostId);
    }

    /// <summary>Gets the title.</summary>
    public string Title { get; }

    /// <summary>Gets the orchestrator's part.</summary>
    public LaneViewModel Main { get; }

    /// <summary>Gets the orchestrator's part followed by the sub-tasks.</summary>
    public ObservableCollection<LaneViewModel> Lanes { get; }

    /// <summary>Gets the open questions.</summary>
    public ObservableCollection<ApprovalViewModel> Approvals { get; } = [];

    /// <summary>Gets or sets the part that is shown.</summary>
    public LaneViewModel? SelectedLane { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the grid works on it.</summary>
    public bool IsActive => !Main.Phase.IsFinished;

    /// <summary>Gets a value indicating whether there are sub-tasks.</summary>
    public bool HasSubTasks => Lanes.Count > 1;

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

    /// <summary>Gets or sets the project of the task.</summary>
    public Guid ProjectId { get; set; }

    /// <summary>Gets or sets the node that was asked to lead.</summary>
    public NodeProfile? Leader { get; set; }

    /// <summary>Starts a task in this conversation.</summary>
    /// <param name="summary">The task.</param>
    /// <param name="hostId">The host that leads it.</param>
    internal void Begin(RunSummary summary, Guid hostId)
    {
        (TaskId, HostId, Epoch, Prompt) = (summary.RunId, hostId, summary.Epoch, summary.Prompt);
        (LogId, IsConfirmed) = (Guid.Empty, false);
        var key = new LaneKey(summary.RunId, 0);
        _lanes[key] = Main;
        Main.Begin(key, summary.Prompt);
        SelectedLane = Main;
        Raise(nameof(IsActive));
    }

    /// <summary>Checks whether a host tells the task from the start: it took the task over, or it was restarted and numbers its events from one again.</summary>
    /// <param name="summary">What the host says about the task.</param>
    /// <param name="hostId">The host.</param>
    /// <returns>Whether what is shown must be replaced.</returns>
    internal bool MustRestart(RunSummary summary, Guid hostId) => TaskId == summary.RunId
        && (HostId == hostId ? IsActive && LogId != Guid.Empty && LogId != summary.LogId : summary.Epoch > Epoch);

    /// <summary>Shows the task again from the start, because another host leads it now or its host was restarted. What was said before stays.</summary>
    /// <param name="summary">The task.</param>
    /// <param name="hostId">The host that leads it.</param>
    internal void Restart(RunSummary summary, Guid hostId)
    {
        Approvals.Clear();
        Main.Rewind();
        SelectedLane = Main;
        for (var index = Lanes.Count - 1; index > 0; index--)
        {
            // The sub-tasks of earlier requests stay.
            if (Lanes[index].Key.RunId != summary.RunId)
            {
                continue;
            }

            _ = _lanes.Remove(Lanes[index].Key);
            Lanes.RemoveAt(index);
        }

        Session = string.Empty;
        Leader = null;
        Raise(nameof(HasSubTasks));
        Begin(summary, hostId);
    }

    /// <summary>Tells the views that the task may have ended.</summary>
    internal void Refresh()
    {
        Approvals.Clear();
        Raise(nameof(IsActive));
    }

    /// <summary>Applies an event.</summary>
    /// <param name="item">The event.</param>
    internal void Apply(in FeedEvent item)
    {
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

    /// <summary>Adds a sub-task.</summary>
    /// <param name="key">Its part of the task.</param>
    /// <param name="info">Who works on what.</param>
    private void AddLane(LaneKey key, LaneInfo info)
    {
        var lane = new LaneViewModel(key, info);
        lane.Begin(key, info.Prompt);
        _lanes[key] = lane;
        Lanes.Add(lane);
        Raise(nameof(HasSubTasks));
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
                    Raise(nameof(IsActive));
                    if (lane.Phase.IsFinished)
                    {
                        RemoveApprovals(lane, 0);
                    }

                    break;
                }

            case FeedKind.Session when lane == Main:
                {
                    Session = (string)item.Value!;
                    break;
                }

            case FeedKind.Activity when lane == Main && item.Value is RunActivity { Title: "New orchestrator" }:
                {
                    // The conversation belongs to the old leader's agent.
                    Leader = null;
                    break;
                }

            case FeedKind.Approval:
                {
                    Approvals.Add(new(lane, item.Number, (RunActivity)item.Value!, (approval, isAllowed) => _answer(this, approval, isAllowed)));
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
            if (approval.Lane == lane && (number == 0 || approval.Number == number))
            {
                Approvals.RemoveAt(index);
            }
        }
    }
}
