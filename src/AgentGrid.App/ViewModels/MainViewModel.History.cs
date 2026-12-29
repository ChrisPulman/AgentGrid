// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Tracks host events and restores conversations held by the Master.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates a reporting session that refreshes from retained tasks and connected installations.</summary>
    /// <returns>The fleet dashboard.</returns>
    internal FleetViewModel OpenFleet() => new(_store.Folder, CaptureConversations, () => [.. Settings.Nodes]);

    /// <summary>Matches plan labels to installations in the current turn, including completed assignments.</summary>
    private void ShowWorkerLabels()
    {
        var labels = new Dictionary<(Guid Host, string Installation), string>();
        if (Selected is { } thread)
        {
            foreach (var lane in thread.Lanes)
            {
                if (lane.Key.RunId == thread.TaskId && lane.Worker.Host != Guid.Empty)
                {
                    labels[lane.Worker] = lane.Badge;
                }
            }
        }

        foreach (var node in ListNodes())
        {
            node.ActivityLabel = labels.GetValueOrDefault((node.HostId, node.InstallationId), string.Empty);
        }
    }

    /// <summary>Tracks attention without suppressing outstanding user decisions.</summary>
    /// <param name="thread">The affected conversation.</param>
    /// <param name="item">The new event.</param>
    /// <param name="before">The original task state.</param>
    private void TrackActivity(ThreadViewModel thread, in FeedEvent item, (bool IsActive, bool IsPaused) before)
    {
        if (thread == Selected && item.Kind == FeedKind.Lane)
        {
            ShowWorkerLabels();
        }

        Inbox.Track(thread, item);
        _access?.Track(thread, item);
        if (item.Kind == FeedKind.Approval || !Inbox.IsQuiet(thread))
        {
            Attention.Follow(thread, item, before, () => Selected == thread && !Settings.IsOpen && !Inbox.IsOpen);
        }
    }

    /// <summary>Handles an event of a host.</summary>
    /// <param name="item">The event.</param>
    private void OnEvent(FeedEvent item)
    {
        _timing.Observe(item);
        if (item.Value is RunSummary[] runs)
        {
            OnRuns(item.HostId, FilterMachineRuns(item.HostId, runs));
        }
        else if (_threads.TryGetValue(item.Lane.RunId, out var thread) && thread.HostId == item.HostId)
        {
            var before = (thread.IsActive, thread.Main.IsPaused);
            thread.Apply(item);
            NoteArrival(item);
            TrackActivity(thread, item, before);

            if (item.Kind is not (FeedKind.Progress or FeedKind.Usage))
            {
                _historyDirty = true;
            }

            if (item.Kind == FeedKind.Phase && !thread.IsActive && item.Lane.Lane == 0)
            {
                Advance(thread);
                _ = Projects.Selected.RefreshAsync();
            }
        }
        else
        {
            _quick.Apply(item, FindHost(item.HostId)?.Link);
        }
    }

    /// <summary>Follows the tasks of a host, also when they came from another host or an earlier start of this program.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="runs">Its runs and tasks.</param>
    private void OnRuns(Guid hostId, RunSummary[] runs)
    {
        if (FindHost(hostId) is not { } host)
        {
            return;
        }

        // A task that goes on with another one comes after it.
        var known = _threads.Count;
        var waiting = new List<RunSummary>(runs);
        _ = waiting.RemoveAll(static run => !run.IsTask);
        while (waiting.Count > 0)
        {
            var next = Math.Max(0, waiting.FindIndex(run => !waiting.Exists(other => other.RunId == run.PreviousId)));
            OnTask(host, waiting[next]);
            waiting.RemoveAt(next);
        }

        EndLostTasks(host, runs);
        if (_threads.Count == known)
        {
            ShareQueues();
            return;
        }

        // The host may have taken tasks out of a queue.
        SaveQueues();
    }

    /// <summary>Follows a task of a host.</summary>
    /// <param name="host">The host.</param>
    /// <param name="run">The task.</param>
    private void OnTask(HostViewModel host, RunSummary run)
    {
        if (TaskRecords.IsDeleted(_settings, run.RunId))
        {
            // The host was away when the user deleted the task.
            host.Link.ForgetRun(run.RunId);
            return;
        }

        if (!_threads.TryGetValue(run.RunId, out var thread))
        {
            thread = FollowNew(host, run);
        }
        else if (thread.MustRestart(run, host.Saved.Id))
        {
            thread.NeedsReplay = false;
            Restart(thread, run, host);
        }
        else if (thread.HostId != host.Saved.Id)
        {
            return;
        }
        else if (thread.TaskId == run.RunId && thread.Learn(run))
        {
            Tasks.Arrange();
        }

        AttachHistory(host, run, thread);
    }

    /// <summary>Subscribes from the last event retained by the master.</summary>
    /// <param name="host">The host.</param>
    /// <param name="run">The advertised run.</param>
    /// <param name="thread">The corresponding conversation.</param>
    private void AttachHistory(HostViewModel host, RunSummary run, ThreadViewModel thread)
    {
        if (thread.TaskId == run.RunId)
        {
            thread.LogId = run.LogId;
        }

        if (_restored.Contains(run.RunId) && thread.TaskId != run.RunId)
        {
            return;
        }

        if (thread.NeedsReplay && thread.TaskId == run.RunId)
        {
            _ = host.Feed.Accept(run.RunId, thread.GetLastSequence());
            thread.NeedsReplay = false;
        }

        _ = host.Link.AttachRun(run.RunId, host.Feed.GetLast(run.RunId));
        _historyDirty = true;
    }

    /// <summary>Follows a task that is new here. One that a host has started from the queue goes on with its conversation.</summary>
    /// <param name="host">The host.</param>
    /// <param name="run">The task.</param>
    /// <returns>The conversation.</returns>
    private ThreadViewModel FollowNew(HostViewModel host, RunSummary run)
    {
        var previous = _threads.GetValueOrDefault(run.PreviousId);
        _ = previous?.Queue.TryTake(run.OrderId);
        if (previous is { IsActive: false, IsConfirmed: true, IsHistory: false } && previous.TaskId == run.PreviousId)
        {
            return Follow(run, host.Saved.Id, previous);
        }

        var thread = Follow(run, host.Saved.Id, null);
        thread.IsHistory = run.Phase.IsFinished;
        previous?.Queue.MoveTo(thread.Queue);
        return thread;
    }

    /// <summary>Ends the tasks a host has forgotten, so that nobody waits for them. Another host that took one over shows it again.</summary>
    /// <param name="host">The host.</param>
    /// <param name="runs">Its runs and tasks.</param>
    private void EndLostTasks(HostViewModel host, RunSummary[] runs)
    {
        foreach (var thread in Threads)
        {
            if (thread.HostId != host.Saved.Id || !thread.IsActive || !thread.IsConfirmed || Array.Exists(runs, run => run.RunId == thread.TaskId))
            {
                continue;
            }

            var lost = new FeedEvent(
                host.Saved.Id,
                FeedKind.Phase,
                new(thread.TaskId, 0),
                0,
                null,
                new PhaseChange(RunPhase.Failed, RunFailure.Unreachable, $"{host.Name} no longer has this task."));
            thread.Apply(lost);
            Inbox.Track(thread, lost);
            thread.Refresh();
            _historyDirty = true;
        }
    }

    /// <summary>Shows a task.</summary>
    /// <param name="summary">The task.</param>
    /// <param name="hostId">The host that leads it.</param>
    /// <param name="thread">The conversation it continues, or <see langword="null"/> for a new one.</param>
    /// <returns>The conversation.</returns>
    private ThreadViewModel Follow(RunSummary summary, Guid hostId, ThreadViewModel? thread)
    {
        if (thread is null)
        {
            thread = new(summary, hostId, Answer, this);
            if (TaskRecords.FindTitle(_settings, summary.RunId) is { } title)
            {
                thread.Rename(title);
            }

            ConnectBranching(thread);
            Tasks.Add(thread);
            Claim(thread);
        }
        else
        {
            thread.Begin(summary, hostId);
            thread.IsHistory = false;
            Tasks.Arrange();
            if (thread.Name.Length > 0)
            {
                // The name goes with the conversation.
                Tasks.Owner.SaveTitle(thread);
            }
        }

        ConnectBranching(thread);
        _threads[summary.RunId] = thread;
        Inbox.Begin(thread);
        ShowWorkerLabels();
        SaveConversations();
        return thread;
    }

    /// <summary>Retains all conversations with their historical requests.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SaveConversations() => Change(known => known with { Conversations = CaptureConversations() });

    /// <summary>Copies the complete applied display state for atomic settings writes.</summary>
    /// <returns>The retained conversations.</returns>
    private SavedConversation[] CaptureConversations()
    {
        var conversations = new SavedConversation[Threads.Count];
        for (var index = 0; index < Threads.Count; index++)
        {
            conversations[index] = Threads[index].Capture();
        }

        return conversations;
    }

    /// <summary>Flushes meaningful host changes once after all events of a frame are applied.</summary>
    private void SavePendingConversations()
    {
        if (!_historyDirty)
        {
            return;
        }

        SaveConversations();
        Inbox.Flush();
        _historyDirty = false;
    }

    /// <summary>Shows retained conversations before hosts connect, including while offline.</summary>
    private void RestoreConversations()
    {
        for (var index = _settings.Conversations.Length - 1; index >= 0; index--)
        {
            var saved = _settings.Conversations[index];
            if (ThreadViewModel.Restore(saved, Answer, this) is not { } thread || HasDeletedRequest(thread))
            {
                continue;
            }

            if (TaskRecords.FindTitle(_settings, thread.TaskId) is { } title)
            {
                thread.Rename(title);
            }

            foreach (var taskId in thread.TaskIds)
            {
                _threads[taskId] = thread;
                _ = _restored.Add(taskId);
            }

            ConnectBranching(thread);
            Tasks.Add(thread);
            Claim(thread);
        }
    }

    /// <summary>Checks whether deletion already removed a retained conversation.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>Whether any request was deleted.</returns>
    private bool HasDeletedRequest(ThreadViewModel thread)
    {
        foreach (var taskId in thread.TaskIds)
        {
            if (TaskRecords.IsDeleted(_settings, taskId))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Sends the user's answers to the agent.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="approval">The questions with their answers.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Answer(ThreadViewModel thread, ApprovalViewModel approval) =>
        FindHost(thread.HostId)?.Link.ResolveApproval(approval.Lane.Key.RunId, approval.Number, approval.GetAnswer());
}
