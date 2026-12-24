// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Gives sub-tasks to nodes, watches them and moves work away from nodes that cannot finish it.</summary>
/// <param name="state">The task.</param>
/// <param name="log">The task's log.</param>
/// <param name="hosts">The hosts.</param>
/// <param name="options">How patient to be.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="save">Saves the task after each change.</param>
internal sealed class SubTaskBoard(
    TaskState state,
    RunLog log,
    PeerHosts hosts,
    OrchestratorOptions options,
    TimeProvider timeProvider,
    Action save) : IDisposable
{
    /// <summary>The most failures of agents before a sub-task is given up.</summary>
    private const int MaxFailures = 3;

    /// <summary>The most sub-tasks the leader's own node works on at a time. The rest waits for other nodes.</summary>
    private const int MaxOwn = 1;

    /// <summary>How often to look at the nodes.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    /// <summary>How long it takes until a new run shows in the load of its host.</summary>
    private static readonly TimeSpan StatusDelay = TimeSpan.FromMilliseconds(1500);

    /// <summary>The sub-tasks nodes work on.</summary>
    private readonly Dictionary<SubTaskState, RemoteRun> _active = [];

    /// <summary>Writes the instructions.</summary>
    private readonly PromptWriter _writer = new(state, hosts);

    /// <summary>The number of the last lane.</summary>
    private int _lastLane;

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var (task, run) in _active)
        {
            hosts.Find(task.Worker!.HostId)?.Release(run.Request.RunId);
            run.Dispose();
        }

        _active.Clear();
    }

    /// <summary>Shows the sub-tasks of the last orchestrator and follows the ones that still run.</summary>
    internal void Adopt()
    {
        foreach (var task in state.SubTasks)
        {
            if (task.Worker is not { } worker)
            {
                continue;
            }

            var lane = OpenLane(task, worker);
            if (task.Phase == SubTaskPhase.Running)
            {
                Follow(task, worker, lane);
                continue;
            }

            log.Text(lane, OutputChannel.Answer, System.Text.Encoding.UTF8.GetBytes(task.Result));
            log.SetPhase(lane, new(task.Phase == SubTaskPhase.Done ? RunPhase.Completed : RunPhase.Failed));
        }
    }

    /// <summary>Works until every sub-task is finished or given up.</summary>
    /// <param name="cancellationToken">Stops the work, but not the nodes.</param>
    /// <returns>A task that ends with the last sub-task.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        var shown = -1;
        using var timer = new PeriodicTimer(Interval);
        while (true)
        {
            Check();
            Assign();
            var open = CountOpen();
            if (open == 0)
            {
                return;
            }

            if (open != shown)
            {
                shown = open;
                log.SetPhase(0, new(RunPhase.Running, RunFailure.None, $"Waiting for {open} sub-task{(open == 1 ? string.Empty : "s")}."));
            }

            _ = await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Stops every node that works for this task.</summary>
    internal void StopAll()
    {
        foreach (var (task, run) in _active)
        {
            hosts.Find(task.Worker!.HostId)?.Abandon(run.Request.RunId);
            log.SetPhase(run.Lane, new(RunPhase.Cancelled));
        }
    }

    /// <summary>Puts a sub-task back in line, or gives it up when agents keep failing at it.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="end">How the last node ended.</param>
    private static void Retry(SubTaskState task, PhaseChange end)
    {
        task.Phase = SubTaskPhase.Pending;
        if (end.Failure is RunFailure.UsageLimit or RunFailure.HostCapacity or RunFailure.Unreachable)
        {
            // The node is fine and the sub-task is too. The node takes no work until it recovers.
            return;
        }

        task.Failures++;
        task.Excluded.Add(task.Worker!);
        if (task.Failures < MaxFailures)
        {
            return;
        }

        task.Phase = SubTaskPhase.Failed;
        task.Result = end.Message;
    }

    /// <summary>Counts the sub-tasks that are not finished.</summary>
    /// <returns>The number.</returns>
    private int CountOpen()
    {
        var count = 0;
        foreach (var task in state.SubTasks)
        {
            count += task.IsClosed ? 0 : 1;
        }

        return count;
    }

    /// <summary>Opens a lane for a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <returns>The lane.</returns>
    private int OpenLane(SubTaskState task, NodeProfile worker)
    {
        _lastLane++;
        var host = hosts.Find(worker.HostId)?.Member.Name ?? string.Empty;
        log.Open(_lastLane, new(task.Title, worker.Name, host, worker.Model, task.Prompt));
        return _lastLane;
    }

    /// <summary>Follows a sub-task that another orchestrator handed out.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <param name="lane">The lane.</param>
    private void Follow(SubTaskState task, NodeProfile worker, int lane)
    {
        if (hosts.Find(worker.HostId) is not { } host)
        {
            task.Phase = SubTaskPhase.Pending;
            return;
        }

        var run = new RemoteRun(CreateRequest(task, worker, task.RunId), log, lane, timeProvider) { IsAdopted = true };
        _active.Add(task, run);
        host.Follow(run);
    }

    /// <summary>Creates the run of a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <param name="runId">The identifier of the run.</param>
    /// <returns>The request for the host.</returns>
    private RunRequest CreateRequest(SubTaskState task, NodeProfile worker, Guid runId) => new(
        runId,
        worker.InstallationId,
        worker.Name,
        worker.Model,
        worker.Effort,
        worker.Permission,
        worker.WorkingDirectory,
        worker.Instructions,
        _writer.WriteSubTask(task),
        string.Empty,
        state.Request.TaskId,
        state.Epoch);

    /// <summary>Looks at every node that works.</summary>
    private void Check()
    {
        foreach (var (task, run) in _active)
        {
            if (run.Completion.IsCompletedSuccessfully)
            {
                hosts.Find(task.Worker!.HostId)?.Forget(run.Request.RunId);
                Close(task, run, run.Completion.Result);
            }
            else if (FindDelay(run) is { } delay)
            {
                hosts.Find(task.Worker!.HostId)?.Abandon(run.Request.RunId);
                Close(task, run, delay);
            }
        }
    }

    /// <summary>Decides whether a node has kept its work for too long.</summary>
    /// <param name="run">The run.</param>
    /// <returns>The reason to take the work away, or <see langword="null"/>.</returns>
    private PhaseChange? FindDelay(RemoteRun run)
    {
        if (run.SinceContact > TimeSpan.FromSeconds(options.UnreachableSeconds) && run.Phase != RunPhase.Queued)
        {
            return new(RunPhase.Failed, RunFailure.Unreachable, "The node has not reported for too long.");
        }

        if (run.Phase == RunPhase.Queued && run.Age > TimeSpan.FromSeconds(options.QueuedSeconds))
        {
            return new(RunPhase.Failed, RunFailure.HostCapacity, "The host has been too busy to start.");
        }

        return run.Phase == RunPhase.Running && run.Silence > TimeSpan.FromSeconds(options.SilentSeconds)
            ? new(RunPhase.Failed, RunFailure.Agent, "The agent has reported nothing for too long.")
            : null;
    }

    /// <summary>Records how a node ended its work and decides what happens to the sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="run">The run.</param>
    /// <param name="end">How it ended.</param>
    private void Close(SubTaskState task, RemoteRun run, PhaseChange end)
    {
        _ = _active.Remove(task);
        if (end.Phase == RunPhase.Completed)
        {
            task.Phase = SubTaskPhase.Done;
            task.Result = run.GetAnswer();
        }
        else
        {
            Retry(task, end);
            var next = task.Phase == SubTaskPhase.Pending ? " Another node takes over." : string.Empty;
            log.SetPhase(run.Lane, new(RunPhase.Failed, end.Failure, end.Message + next));
        }

        run.Dispose();
        save();
    }

    /// <summary>Gives waiting sub-tasks to free nodes.</summary>
    private void Assign()
    {
        var hasOpening = false;
        foreach (var task in state.SubTasks)
        {
            if (task.Phase != SubTaskPhase.Pending || !IsUnblocked(task))
            {
                continue;
            }

            hasOpening = true;
            if (Pick(task) is { } worker)
            {
                Start(task, worker);
            }
        }

        if (hasOpening || _active.Count > 0)
        {
            return;
        }

        // Nothing runs and nothing can start, so the rest waits for each other in a circle.
        foreach (var task in state.SubTasks)
        {
            if (task.Phase == SubTaskPhase.Pending)
            {
                GiveUp(task, "It waits for sub-tasks that wait for it.");
            }
        }
    }

    /// <summary>Checks whether everything a sub-task needs is finished. One that needs a failed sub-task is given up.</summary>
    /// <param name="task">The sub-task.</param>
    /// <returns>Whether it can start.</returns>
    private bool IsUnblocked(SubTaskState task)
    {
        foreach (var id in task.After)
        {
            if (state.Find(id) is not { } source || source.Phase == SubTaskPhase.Done)
            {
                continue;
            }

            if (source.Phase == SubTaskPhase.Failed)
            {
                GiveUp(task, $"It needs {source.Id}, which failed.");
            }

            return false;
        }

        return true;
    }

    /// <summary>Gives a sub-task up.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="reason">Why.</param>
    private void GiveUp(SubTaskState task, string reason)
    {
        task.Phase = SubTaskPhase.Failed;
        task.Result = reason;
        save();
    }

    /// <summary>Chooses a node for a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <returns>The node, or <see langword="null"/> when none is free.</returns>
    private NodeProfile? Pick(SubTaskState task)
    {
        NodeProfile? best = null;
        var lowest = double.MaxValue;
        var hasCandidate = false;
        foreach (var worker in state.ListWorkers())
        {
            if (FindReady(task, worker) is not { } host)
            {
                continue;
            }

            hasCandidate = true;
            if (task.Preferred?.IsSameNode(worker) == true)
            {
                // The orchestrator had a reason to choose this node, so the sub-task waits until it has room.
                return IsFree(worker, host) ? worker : null;
            }

            var score = IsFree(worker, host) ? Score(worker, host) : double.MaxValue;
            if (score >= lowest)
            {
                continue;
            }

            lowest = score;
            best = worker;
        }

        if (!hasCandidate)
        {
            // Every node that is ready has failed at it, so each gets another chance.
            task.Excluded.Clear();
        }

        return best;
    }

    /// <summary>Finds the host of a node that may work on a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <returns>The host, or <see langword="null"/> when the node is not ready or has failed at the sub-task.</returns>
    private PeerHost? FindReady(SubTaskState task, NodeProfile worker)
    {
        var host = hosts.Find(worker.HostId);
        return host?.DescribeProblem(worker.InstallationId).Length == 0 && !task.Excluded.Exists(worker.IsSameNode) ? host : null;
    }

    /// <summary>Checks whether a node has room.</summary>
    /// <param name="worker">The node.</param>
    /// <param name="host">Its host.</param>
    /// <returns>Whether it has.</returns>
    private bool IsFree(NodeProfile worker, PeerHost host)
    {
        var status = host.View.Status;
        var free = status.Capacity - status.Running - status.Queued;
        var own = 0;
        foreach (var (task, run) in _active)
        {
            free -= task.Worker!.HostId == worker.HostId && run.Age < StatusDelay ? 1 : 0;
            own += task.Worker.IsSameNode(state.Leader) ? 1 : 0;
        }

        return free > 0 && (own < MaxOwn || !worker.IsSameNode(state.Leader));
    }

    /// <summary>Rates a node. Lower is better.</summary>
    /// <param name="worker">The node.</param>
    /// <param name="host">Its host.</param>
    /// <returns>The rating.</returns>
    private double Score(NodeProfile worker, PeerHost host)
    {
        const double OwnNode = 1000;
        const double FullLoad = 100;
        var status = host.View.Status;
        var score = (status.CpuPercent / FullLoad) + ((double)status.Running / Math.Max(1, status.Capacity));
        score += worker.IsSameNode(state.Leader) ? OwnNode : 0;
        foreach (var task in _active.Keys)
        {
            // Spreading work over accounts matters more than the load of a host.
            score += task.Worker!.IsSameNode(worker) ? FullLoad : 0;
        }

        return score;
    }

    /// <summary>Starts a sub-task on a node.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    private void Start(SubTaskState task, NodeProfile worker)
    {
        var host = hosts.Find(worker.HostId)!;
        task.RunId = Guid.NewGuid();
        task.Worker = worker;
        var run = new RemoteRun(CreateRequest(task, worker, task.RunId), log, OpenLane(task, worker), timeProvider);
        if (!host.Start(run))
        {
            log.SetPhase(run.Lane, new(RunPhase.Failed, RunFailure.Unreachable, "The host was lost. Another node takes over."));
            run.Dispose();
            return;
        }

        task.Phase = SubTaskPhase.Running;
        _active.Add(task, run);
        save();
    }
}
