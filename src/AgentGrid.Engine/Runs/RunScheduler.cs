// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Resources;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Runs;

/// <summary>Starts runs only while the host has room and keeps the rest in order.</summary>
/// <param name="launch">Runs an agent to the end of its turn.</param>
/// <param name="release">Deletes what a run left behind when it is forgotten.</param>
/// <param name="limits">The limits in force.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="processors">The number of processors.</param>
/// <param name="hostId">The node owning these attempts.</param>
internal sealed class RunScheduler(
    Func<RunExecution, Task> launch,
    Action<RunRequest> release,
    NodeLimits limits,
    TimeProvider timeProvider,
    int processors,
    Guid hostId = default) : IDisposable
{
    /// <summary>The most runs that may wait.</summary>
    private const int MaxWaiting = 1000;

    /// <summary>The most finished runs to remember.</summary>
    private const int MaxFinished = 40;

    /// <summary>How long it takes until an agent's use shows in the host's load.</summary>
    private static readonly TimeSpan WarmUp = TimeSpan.FromSeconds(20);

    /// <summary>How long memory must stay short before a run is stopped, and then before the next one is.</summary>
    private static readonly TimeSpan CriticalPatience = TimeSpan.FromSeconds(10);

    /// <summary>How long an orchestrator may take to collect the result of a run before the host stops for an update.</summary>
    private static readonly TimeSpan CollectTime = TimeSpan.FromMinutes(5);

    /// <summary>How long an agent may wait for an approval before it no longer keeps the host from an update.</summary>
    private static readonly TimeSpan AnswerTime = TimeSpan.FromMinutes(15);

    /// <summary>Guards everything below.</summary>
    private readonly Lock _gate = new();

    /// <summary>All runs in the order they arrived.</summary>
    private readonly OrderedDictionary<Guid, RunExecution> _runs = [];

    /// <summary>The runs that wait for room.</summary>
    private readonly LinkedList<RunExecution> _waiting = [];

    /// <summary>The runs whose agents are at work.</summary>
    private readonly List<RunExecution> _running = [];

    /// <summary>The node's load.</summary>
    private readonly StateSignal<NodeStatus> _status = new(default);

    /// <summary>The host's load, or <see langword="null"/> before the first reading.</summary>
    private HostLoad? _load;

    /// <summary>Since when memory has been critically short, as a timestamp, or zero.</summary>
    private long _criticalSince;

    /// <summary>The limits in force.</summary>
    private NodeLimits _limits = limits;

    /// <summary>Whether the host makes room for its update, so that only the user who sits at it starts new agents.</summary>
    private bool _isClosing;

    /// <summary>Whether no agent starts any more, because the host stops for its update.</summary>
    private bool _isHeld;

    /// <summary>Gets the node's load.</summary>
    public StateSignal<NodeStatus> Status => _status;

    /// <summary>Gets a value indicating whether no agent is at work.</summary>
    public bool IsIdle
    {
        get
        {
            lock (_gate)
            {
                return _running.Count == 0;
            }
        }
    }

    /// <summary>Gets the conversation reservations shared with interactive CLI sessions.</summary>
    internal SessionLeases Leases { get; } = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var run in _runs.Values)
            {
                run.Dispose();
            }

            _runs.Clear();
        }

        _status.Dispose();
    }

    /// <summary>Accepts a run. A repeated request changes nothing.</summary>
    /// <param name="request">The request.</param>
    /// <param name="follower">The master to keep up to date.</param>
    /// <param name="memoryOwner">The original authenticated credential hash, retained in memory only.</param>
    /// <param name="deviceOwner">Verified pairing on the device host for this turn.</param>
    internal void Submit(RunRequest request, FrameSender follower, string? memoryOwner = null, string? deviceOwner = null)
    {
        lock (_gate)
        {
            if (_runs.TryGetValue(request.RunId, out var existing))
            {
                existing.Log.Attach(follower, 0);
                return;
            }

            var run = new RunExecution(request, timeProvider) { HostId = hostId, ToolOwner = memoryOwner, DeviceOwner = deviceOwner };
            run.Log.Attach(follower, 0);
            if (memoryOwner is not null)
            {
                run.AttachMemory(memoryOwner, follower);
            }

            _runs.Add(request.RunId, run);
            var problem = FindProblem(request);
            if (problem.Length > 0)
            {
                run.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Refused, problem));
                ForgetOldest();
                return;
            }

            run.Log.SetPhase(0, new(RunPhase.Queued));
            _ = _waiting.AddLast(run);
        }

        Pump();
    }

    /// <summary>Finds a run.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>The run, or <see langword="null"/> when the node does not remember it.</returns>
    internal RunExecution? Find(Guid runId)
    {
        lock (_gate)
        {
            return _runs.GetValueOrDefault(runId);
        }
    }

    /// <summary>Stops a run, whether it waits or works.</summary>
    /// <param name="runId">The run.</param>
    internal void Cancel(Guid runId)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(runId, out var run))
            {
                return;
            }

            if (_waiting.Remove(run))
            {
                run.Log.SetPhase(0, new(RunPhase.Cancelled));
            }
            else if (!_running.Contains(run) && !run.Log.Phase.IsFinished)
            {
                run.Stop(new(RunPhase.Cancelled));
                run.Log.SetPhase(0, run.StopReason);
            }
            else if (!run.Log.Phase.IsFinished)
            {
                run.Stop(new(RunPhase.Cancelled));
            }
        }

        Pump();
    }

    /// <summary>Suspends or resumes a run while retaining its identity and working files.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="paused">Whether to suspend the run.</param>
    internal void SetPaused(Guid runId, bool paused)
    {
        lock (_gate)
        {
            if (!_runs.TryGetValue(runId, out var run) || run.Log.Phase.IsFinished || run.IsStopped || run.PauseRequested == paused)
            {
                return;
            }

            run.PauseRequested = paused;
            if (paused)
            {
                if (_running.Contains(run))
                {
                    run.Log.SetPhase(0, new(RunPhase.Pausing));
                    run.Interrupt();
                }
                else
                {
                    _ = _waiting.Remove(run);
                    run.Log.SetPhase(0, new(RunPhase.Paused));
                }
            }
            else if (!_running.Contains(run))
            {
                if (run.DeferredCompletion is { } completion)
                {
                    run.Log.SetPhase(0, completion);
                }
                else
                {
                    run.Log.SetPhase(0, new(RunPhase.Queued));
                    _ = _waiting.AddLast(run);
                }
            }
        }

        Pump();
    }

    /// <summary>Stops every run, because the host stops. An orchestrator elsewhere gives the work to another host then.</summary>
    internal void CancelAll()
    {
        var end = new PhaseChange(RunPhase.Failed, RunFailure.Unreachable, "The host is stopping or starting again.");
        lock (_gate)
        {
            _isHeld = true;
            foreach (var run in _waiting)
            {
                run.Log.SetPhase(0, end);
            }

            _waiting.Clear();
            foreach (var run in _runs.Values)
            {
                if (run.Log.Phase.IsFinished)
                {
                    continue;
                }

                run.Stop(end);
                if (!_running.Contains(run))
                {
                    run.Log.SetPhase(0, end);
                }
            }
        }
    }

    /// <summary>Keeps new agents of other hosts away for a while, or lets them in again.</summary>
    /// <param name="isClosing">Whether to keep them away.</param>
    internal void SetClosing(bool isClosing)
    {
        lock (_gate)
        {
            _isClosing = isClosing;
        }
    }

    /// <summary>Stops starting agents when none is at work and all results were collected.</summary>
    /// <param name="isNow">Whether to stop in any case.</param>
    /// <returns>Whether no agent starts any more.</returns>
    internal bool TryHold(bool isNow)
    {
        lock (_gate)
        {
            foreach (var run in _runs.Values)
            {
                var isBusy = run.Log.Phase switch
                {
                    RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled => _running.Contains(run) || run.Rest < CollectTime,

                    // The orchestrator restores a paused task. Direct sessions have no task checkpoint.
                    RunPhase.Paused => _running.Contains(run) || (run.IsOwn && run.Request.TaskId == Guid.Empty),
                    RunPhase.Queued => run.IsOwn,
                    RunPhase.AwaitingApproval => run.Rest < AnswerTime,
                    _ => true,
                };
                if (isBusy && !isNow)
                {
                    return false;
                }
            }

            _isHeld = true;
            return true;
        }
    }

    /// <summary>Forgets a finished run.</summary>
    /// <param name="runId">The run.</param>
    internal void Forget(Guid runId)
    {
        lock (_gate)
        {
            if (_runs.TryGetValue(runId, out var run) && run.Log.Phase.IsFinished && !_running.Contains(run))
            {
                _ = _runs.Remove(runId);
                run.Dispose();
                release(run.Request);
            }
        }
    }

    /// <summary>Removes a master from every run.</summary>
    /// <param name="follower">The master.</param>
    internal void Detach(FrameSender follower)
    {
        lock (_gate)
        {
            foreach (var run in _runs.Values)
            {
                run.Log.Detach(follower);
            }
        }
    }

    /// <summary>Lists the runs the node remembers.</summary>
    /// <returns>The runs.</returns>
    internal RunSummary[] Snapshot()
    {
        lock (_gate)
        {
            var items = new RunSummary[_runs.Count];
            for (var index = 0; index < items.Length; index++)
            {
                var run = _runs.GetAt(index).Value;
                items[index] = new(run.Request.RunId, IsTask: false, run.Log.Id, run.Request.Epoch, run.Log.Phase, run.Request.Prompt);
            }

            return items;
        }
    }

    /// <summary>Applies new limits.</summary>
    /// <param name="value">The limits.</param>
    internal void SetLimits(NodeLimits value)
    {
        lock (_gate)
        {
            _limits = value;
        }

        Pump();
    }

    /// <summary>Applies a new reading of the host's load.</summary>
    /// <param name="load">The load.</param>
    internal void SetLoad(in HostLoad load)
    {
        lock (_gate)
        {
            _load = load;
        }

        Pump();
    }

    /// <summary>Lists the folders of the runs the node remembers. The one of a run that was stopped stays, so that its full drive is still seen.</summary>
    /// <returns>The folders.</returns>
    internal HashSet<string> ListFolders()
    {
        var folders = new HashSet<string>();
        lock (_gate)
        {
            foreach (var run in _runs.Values)
            {
                _ = folders.Add(run.Request.WorkingDirectory);
            }
        }

        return folders;
    }

    /// <summary>Checks whether one of some agents works or has work waiting.</summary>
    /// <param name="installationIds">The agents.</param>
    /// <returns>Whether one does.</returns>
    internal bool IsAtWork(string[] installationIds)
    {
        lock (_gate)
        {
            foreach (var run in _runs.Values)
            {
                if ((!run.Log.Phase.IsFinished || _running.Contains(run)) && installationIds.Contains(run.Request.InstallationId))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Tells the followers of each running agent that it is still at work.</summary>
    internal void ReportProgress()
    {
        lock (_gate)
        {
            foreach (var run in _running)
            {
                run.ReportProgress();
            }
        }
    }

    /// <summary>Rejects identity switches or stale owners on an existing task.</summary>
    /// <param name="known">A previously dispatched run.</param>
    /// <param name="next">The proposed dispatch.</param>
    /// <returns>Whether the proposed authority is invalid.</returns>
    private static bool HasStaleBinding(RunRequest known, RunRequest next) =>
        known.SharedMemory != next.SharedMemory || (next.SharedMemory && (known.MemoryBinding.Id != next.MemoryBinding.Id
            || known.MemoryBinding.Project != next.MemoryBinding.Project || known.MemoryBinding.Generation > next.MemoryBinding.Generation
            || (known.MemoryBinding.Generation == next.MemoryBinding.Generation && known.MemoryBinding.Owner != next.MemoryBinding.Owner)));

    /// <summary>Finds a reason not to accept a run.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The reason, or an empty string.</returns>
    private string FindProblem(RunRequest request)
    {
        if (_waiting.Count >= MaxWaiting)
        {
            return "Too many runs are waiting on this host.";
        }

        foreach (var run in _runs.Values)
        {
            if (run.Request.TaskId == request.TaskId && (run.Request.Epoch > request.Epoch || HasStaleBinding(run.Request, request)))
            {
                return "Another orchestrator has taken over this task.";
            }
        }

        return RunValidator.FindProblem(request, _limits);
    }

    /// <summary>Stops every agent when the disk is full, also those of the host's own user, because none can go on without losing work.</summary>
    private void StopForDisk()
    {
        var end = new PhaseChange(RunPhase.Failed, RunFailure.DiskFull, "The computer has run out of disk space.");
        foreach (var run in _waiting)
        {
            run.Log.SetPhase(0, end);
        }

        _waiting.Clear();
        foreach (var run in _running)
        {
            run.Stop(end);
        }
    }

    /// <summary>Stops the newest agent when memory stays critically short, but never one of the host's own user.</summary>
    /// <param name="pressure">The pressure on the host.</param>
    private void Relieve(HostPressure pressure)
    {
        var newest = _running.FindLast(static run => !run.IsOwn && !run.Stopping.IsCancellationRequested);
        if (pressure != HostPressure.Critical || newest is null)
        {
            _criticalSince = 0;
            return;
        }

        if (_criticalSince == 0)
        {
            _criticalSince = timeProvider.GetTimestamp();
        }

        if (timeProvider.GetElapsedTime(_criticalSince) < CriticalPatience)
        {
            return;
        }

        _criticalSince = 0;
        newest.Stop(new(RunPhase.Failed, RunFailure.HostCapacity, "The host ran short of memory, so it stopped this agent."));
    }

    /// <summary>Starts as many waiting runs as fit and publishes the result.</summary>
    private void Pump()
    {
        NodeStatus status;
        lock (_gate)
        {
            if (_load is not { } load)
            {
                return;
            }

            if (load.Disk.State == DiskState.Full)
            {
                StopForDisk();
            }

            var plan = Plan(load);
            while (!_isHeld && FindNext(plan.Capacity) is { } next)
            {
                _waiting.Remove(next);
                Start(next.Value);
                plan = Plan(load);
            }

            Relieve(plan.Pressure);
            status = new(
                load.CpuPercent,
                load.TotalMemory,
                load.AvailableMemory,
                _running.Count,
                _waiting.Count,
                _isClosing ? _running.Count : plan.Capacity,
                plan.Pressure,
                _isClosing ? _running.Count : _limits.MaxAgents) { Disk = load.Disk };
        }

        _status.Value = status;
    }

    /// <summary>Finds the run that starts next.</summary>
    /// <param name="capacity">The number of agents the host can carry now.</param>
    /// <returns>The run, or <see langword="null"/> when the others have to wait.</returns>
    private LinkedListNode<RunExecution>? FindNext(int capacity)
    {
        if (_running.Count < capacity && !_isClosing)
        {
            return _waiting.First;
        }

        if (_running.Count >= _limits.MaxAgents)
        {
            return null;
        }

        // Keep the interactive owner exception for direct sessions. Parallel task turns share the host budget.
        for (var item = _waiting.First; item is not null; item = item.Next)
        {
            if (item.Value.IsOwn && item.Value.Request.TaskId == Guid.Empty)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>Works out the capacity.</summary>
    /// <param name="load">The host's load.</param>
    /// <returns>The plan.</returns>
    private CapacityPlan Plan(in HostLoad load)
    {
        var warming = 0;
        foreach (var run in _running)
        {
            warming += run.Elapsed < WarmUp ? 1 : 0;
        }

        return CapacityPlanner.Plan(load, _limits, _running.Count, warming, processors);
    }

    /// <summary>Starts a run.</summary>
    /// <param name="run">The run.</param>
    private void Start(RunExecution run)
    {
        if (run.Request.StartByUtc is { } deadline && timeProvider.GetUtcNow() > deadline)
        {
            run.Stop(new(RunPhase.Failed, RunFailure.HostCapacity, "The node no longer has enough scheduled time for this assignment."));
            run.Log.SetPhase(0, run.StopReason);
            return;
        }

        var lease = Leases.TryAcquire(run.SessionId);
        if (lease is null)
        {
            run.Stop(new(RunPhase.Failed, RunFailure.Refused, "This native conversation is already active on this node. Close its terminal or wait for its current turn."));
            run.Log.SetPhase(0, run.StopReason);
            return;
        }

        run.SessionClaim = sessionId => Leases.TryBind(lease, sessionId);
        run.Begin();
        _running.Add(run);
        _ = Task.Run(async () =>
        {
            try
            {
                await launch(run).ConfigureAwait(false);
            }
            finally
            {
                run.SessionClaim = null;
                lease.Dispose();
                Finish(run);
            }
        });
    }

    /// <summary>Makes room after a run.</summary>
    /// <param name="run">The run.</param>
    private void Finish(RunExecution run)
    {
        lock (_gate)
        {
            _ = _running.Remove(run);
            run.End();
            if (run.IsStopped)
            {
                run.Log.SetPhase(0, run.StopReason);
            }
            else if (!run.Log.Phase.IsFinished && (run.PauseRequested || run.WasInterrupted))
            {
                run.Log.SetPhase(0, new(RunPhase.Paused));
                if (!run.PauseRequested)
                {
                    if (run.DeferredCompletion is { } completion)
                    {
                        run.Log.SetPhase(0, completion);
                    }
                    else
                    {
                        run.Log.SetPhase(0, new(RunPhase.Queued));
                        _ = _waiting.AddLast(run);
                    }
                }
            }
            else
            {
                run.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Agent, "The agent stopped unexpectedly."));
            }

            ForgetOldest();
        }

        Pump();
    }

    /// <summary>Forgets the oldest finished runs when there are too many.</summary>
    private void ForgetOldest()
    {
        var finished = 0;
        foreach (var run in _runs.Values)
        {
            finished += run.Log.Phase.IsFinished ? 1 : 0;
        }

        for (var index = 0; finished > MaxFinished && index < _runs.Count; index++)
        {
            var run = _runs.GetAt(index).Value;
            if (!run.Log.Phase.IsFinished || _running.Contains(run))
            {
                continue;
            }

            _runs.RemoveAt(index);
            run.Dispose();
            release(run.Request);
            finished--;
            index--;
        }
    }
}
