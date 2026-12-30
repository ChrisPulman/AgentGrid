// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Gives sub-tasks to nodes, watches them and moves work away from nodes that cannot finish it.</summary>
/// <param name="state">The task.</param>
/// <param name="log">The task's log.</param>
/// <param name="hosts">The hosts.</param>
/// <param name="options">How patient to be.</param>
/// <param name="files">The files that belong to prompts.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="save">Saves the task after each change.</param>
internal sealed class SubTaskBoard(
    TaskState state,
    RunLog log,
    PeerHosts hosts,
    OrchestratorOptions options,
    FileStore files,
    TimeProvider timeProvider,
    Action save) : IDisposable
{
    /// <summary>The most failures of agents before a sub-task is given up.</summary>
    private const int MaxFailures = 3;

    /// <summary>How often to look at the nodes.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    /// <summary>The sub-tasks nodes work on.</summary>
    private readonly Dictionary<SubTaskState, SubTaskJob> _active = [];

    /// <summary>Writes the instructions.</summary>
    private readonly PromptWriter _writer = new(state, hosts);

    /// <summary>The latest published accessible usage snapshot.</summary>
    private string _usageSummary = string.Empty;

    /// <summary>The number of the last lane.</summary>
    private int _lastLane;

    /// <summary>Gets the next live question on the coordinator thread.</summary>
    public (WorkerInquiry Question, SubTaskState Assignment)? PendingInquiry
    {
        get
        {
            if (state.Messages.Waiting.Length > 0)
            {
                return null;
            }

            foreach (var (task, job) in _active)
            {
                if (job.Run?.Inquiry is { Reply.IsCompleted: false } inquiry)
                {
                    return (inquiry, task);
                }
            }

            return null;
        }
    }

    /// <summary>Gets the project, or <see langword="null"/> when the nodes share folders.</summary>
    public ProjectExchange? Project
    {
        get;
        init
        {
            field = value;
            _writer.HasCopies = value is not null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var job in _active.Values)
        {
            job.Dispose();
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

    /// <summary>Works until every sub-task is finished or given up, or the user writes something. The nodes go on in that case.</summary>
    /// <param name="cancellationToken">Stops the work, but not the nodes.</param>
    /// <returns>A task that ends then.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        PhaseChange? shown = null;
        using var timer = new PeriodicTimer(Interval);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CheckBudget(null);
            if (state.IsPaused)
            {
                await HoldAsync(null, cancellationToken).ConfigureAwait(false);
                shown = null;
            }

            if (!CheckBeforeAssign())
            {
                continue;
            }

            Assign();
            var open = CountOpen();
            if (ShouldReturn(open))
            {
                return;
            }

            var waiting = WaitingStatus(open);
            if (shown != waiting)
            {
                log.SetPhase(0, waiting);
                shown = waiting;
            }

            _ = await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Watches for a pause while the orchestrator is running or waiting for an answer.</summary>
    /// <param name="work">The current turn or question.</param>
    /// <param name="leader">The active leader turn, if any.</param>
    /// <param name="cancellationToken">Stops the whole task.</param>
    /// <returns>A task that ends when the work is ready and the user allows it to continue.</returns>
    internal async Task WaitForWorkAsync(Task work, RemoteRun? leader, CancellationToken cancellationToken)
    {
        while (true)
        {
            // A cancelled polling delay can win WhenAny synchronously before WaitAsync sees cancellation.
            cancellationToken.ThrowIfCancellationRequested();

            // Observe completion before capturing usage so a finishing provider cannot
            // make this poll return with the snapshot from before its final report.
            var completed = work.IsCompleted;
            CheckBudget(leader);
            if (state.IsPaused)
            {
                await HoldAsync(leader, cancellationToken).ConfigureAwait(false);
                continue;
            }

            // Retire disconnected workers before a clarification can be returned to their old route.
            if (leader is { IsConsultation: true })
            {
                Check();
            }

            if (completed)
            {
                return;
            }

            _ = await Task.WhenAny(work, state.Pause.Requested, Task.Delay(Interval, cancellationToken)).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Stops sub-tasks that the orchestrator does not need any more.</summary>
    /// <param name="ids">Their names.</param>
    internal void Stop(string[] ids)
    {
        foreach (var task in state.SubTasks)
        {
            if (task.IsClosed || !Array.Exists(ids, id => string.Equals(id, task.Id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (_active.Remove(task, out var job))
            {
                _ = Capture(job.Run, task.Worker!, finished: false);
                job.Stop();
                log.SetPhase(job.Lane, new(RunPhase.Cancelled));
                job.Dispose();
            }

            GiveUp(task, "You stopped it.");
            task.IsReported = true;
        }
    }

    /// <summary>Stops every node that works for this task.</summary>
    internal void StopAll()
    {
        foreach (var job in _active.Values)
        {
            job.Stop();
            log.SetPhase(job.Lane, new(RunPhase.Cancelled));
        }
    }

    /// <summary>Puts a sub-task back in line, or gives it up when agents keep failing at it.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="end">How the last node ended.</param>
    private static void Retry(SubTaskState task, PhaseChange end)
    {
        task.Phase = SubTaskPhase.Pending;
        if (end.Failure is RunFailure.UsageLimit or RunFailure.HostCapacity or RunFailure.Unreachable or RunFailure.DiskFull)
        {
            // The node is fine and the sub-task is too. The node takes no work until it recovers.
            return;
        }

        task.OpenSince = null;
        task.Failures++;
        task.Excluded.Add(task.Worker!);
        if (end.Failure != RunFailure.CredentialRefused && task.Failures < MaxFailures)
        {
            return;
        }

        task.Phase = SubTaskPhase.Failed;
        task.Result = end.Message;
    }

    /// <summary>Checks the effective task capabilities including the per-run memory route.</summary>
    /// <param name="agent">The installed agent.</param>
    /// <param name="tool">The requested capability.</param>
    /// <returns>Whether the agent has access for this task.</returns>
    private bool HasTool(AgentInstallation? agent, string tool) =>
        agent is not null && (agent.Has(tool) || (state.Request.SharedMemory && ToolPicker.IsSharedMemory(tool)));

    /// <summary>Counts the skills and MCP servers of a sub-task that a node does not have.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <param name="host">Its host.</param>
    /// <returns>The number.</returns>
    private int CountMissing(SubTaskState task, NodeProfile worker, PeerHost host)
    {
        var agent = host.FindAgent(worker.InstallationId);
        var count = 0;
        foreach (var tool in ToolFamily.Distinct(task.Tools))
        {
            count += HasTool(agent, tool) ? 0 : 1;
        }

        return count;
    }

    /// <summary>Checks if the leader needs to process results or new instructions.</summary>
    /// <param name="open">The number of unfinished workers.</param>
    /// <returns>Whether the wait can end.</returns>
    private bool ShouldReturn(int open) => open == 0 || state.Messages.Waiting.Length > 0 || PendingInquiry is not null;

    /// <summary>Checkpoints the hold and waits for every agent before exposing Resume to the master.</summary>
    /// <param name="leader">The leader's current turn, if any.</param>
    /// <param name="cancellationToken">Stops the task even when suspended.</param>
    /// <returns>The hold, including the wait for the user.</returns>
    private async Task HoldAsync(RemoteRun? leader, CancellationToken cancellationToken)
    {
        var resume = state.Pause.Resumed;
        save();
        var message = $"{state.BudgetPause} Waiting for all working nodes to pause.".Trim();
        log.SetPhase(0, new(RunPhase.Pausing, RunFailure.None, message));
        while (!resume.IsCompleted && !SignalNodes(leader, paused: true))
        {
            await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
        }

        if (leader is { Session.Length: > 0 })
        {
            state.Session = leader.Session;
        }

        if (!resume.IsCompleted)
        {
            save();
            log.SetPhase(0, new(RunPhase.Paused, RunFailure.None, state.BudgetPause.Length > 0 ? state.BudgetPause : "Paused by the user."));
            await resume.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        save();
        CheckBudget(leader);
        if (state.IsPaused)
        {
            return;
        }

        log.SetPhase(0, new(RunPhase.Running, RunFailure.None, "Resuming work."));
        _ = SignalNodes(leader, paused: false);
    }

    /// <summary>Sends control messages to all active nodes, including workers still busy during a steering turn.</summary>
    /// <param name="leader">The leader's current turn, if any.</param>
    /// <param name="paused">Whether to pause or resume.</param>
    /// <returns>Whether every active run has acknowledged the hold.</returns>
    private bool SignalNodes(RemoteRun? leader, bool paused)
    {
        var ready = true;
        foreach (var job in _active.Values)
        {
            ready &= job.SetPaused(paused);
        }

        if (leader is null || leader.Completion.IsCompleted)
        {
            return ready;
        }

        var host = hosts.Find(state.Leader.HostId)!;
        if (!paused || (host.IsOnline && leader.Phase is not (RunPhase.Paused or RunPhase.Pausing)))
        {
            host.SetPaused(leader.Request.RunId, paused);
        }

        return ready && leader.Phase == RunPhase.Paused;
    }

    /// <summary>Finds the host whose full disk keeps all work from going on.</summary>
    /// <returns>Its name, or an empty string when something else can work.</returns>
    private string FindFull()
    {
        var name = string.Empty;
        foreach (var worker in _active.Count > 0 ? [] : state.ListWorkers())
        {
            var host = hosts.Find(worker.HostId);
            if (host?.DescribeProblem(worker.InstallationId).Length == 0)
            {
                return string.Empty;
            }

            name = host is { IsOnline: true, IsFull: true } ? host.Member.Name : name;
        }

        return name;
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
        log.Open(_lastLane, new(task.Title, worker.Name, host, worker.Model, task.Prompt)
        {
            WorkerLabel = _writer.LabelFor(worker),
            AssignmentId = task.Id,
            WorkerHostId = worker.HostId,
            InstallationId = worker.InstallationId,
        });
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
            log.SetPhase(lane, new(RunPhase.Failed, RunFailure.Unreachable, "The host is no longer in the grid. Another node takes over."));
            return;
        }

        var slot = hosts.Workers.Reserve(() => worker)!;
        var request = CreateRequest(task, worker);
        var job = new SubTaskJob(task, host, log, lane, Project, timeProvider) { Memory = request.SharedMemory ? state.Memory : null, Slot = slot };
        _active.Add(task, job);
        job.Follow(request);
    }

    /// <summary>Creates the run of a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <returns>The request for the host.</returns>
    private RunRequest CreateRequest(SubTaskState task, NodeProfile worker)
    {
        using var consent = state.EnterMemoryScope();
        return CreateWorkerRequest(task, worker);
    }

    /// <summary>Builds the provider context and memory scope from the same consent snapshot.</summary>
    /// <param name="task">The assignment.</param>
    /// <param name="worker">The selected worker.</param>
    /// <returns>The physical run.</returns>
    private RunRequest CreateWorkerRequest(SubTaskState task, NodeProfile worker) => new(
        task.RunId,
        worker.InstallationId,
        worker.Name,
        worker.Model,
        worker.Effort,
        worker.Permission,
        state.FindFolder(worker),
        _writer.WriteWorkerInstructions(worker),
        _writer.WriteSubTask(task, worker),
        string.Empty,
        state.Request.TaskId,
        state.Epoch)
    {
        Attachments = state.Request.Attachments,
        MasterHostId = state.Request.MasterHostId,
        Device = TaskDeviceRouting.Select(state.EffectiveDevice, worker.HostId, hosts.Find(worker.HostId)?.FindAgent(worker.InstallationId)?.IsHosted == true),
        IsUltracode = worker.IsUltracode,
        StartByUtc = task.StartBy(worker, timeProvider.GetUtcNow()),
        ToolProjectId = state.Request.Project?.Id ?? Guid.Empty,
        MemoryBinding = state.Binding,
        SharedMemory = state.Request.SharedMemory,
        AllowCloudMemory = state.Request.AllowCloudMemory,
    };

    /// <summary>Looks at every node that works.</summary>
    private void Check()
    {
        foreach (var (task, job) in _active)
        {
            if (job.Completion.IsCompletedSuccessfully)
            {
                Close(task, job, job.Completion.Result);
            }
            else if (job.Run is { Phase: RunPhase.Paused } && !state.IsPaused)
            {
                // A reattached worker may have missed the original resume message.
                _ = job.SetPaused(false);
            }
            else if (job.Run is { Phase.IsFinished: false } run && FindDelay(run, task.Worker!) is { } delay)
            {
                job.Stop();
                Close(task, job, delay);
            }
        }
    }

    /// <summary>Decides whether a node has kept its work for too long.</summary>
    /// <param name="run">The run.</param>
    /// <param name="worker">Current assignment.</param>
    /// <returns>The reason to take the work away, or <see langword="null"/>.</returns>
    private PhaseChange? FindDelay(RemoteRun run, NodeProfile worker)
    {
        if (run.SinceContact > TimeSpan.FromSeconds(options.UnreachableSeconds) && run.Phase != RunPhase.Queued)
        {
            return new(RunPhase.Failed, RunFailure.Unreachable, "The node has not reported for too long.");
        }

        if (run.Phase == RunPhase.Queued && run.SinceContact > TimeSpan.FromSeconds(options.QueuedSeconds)
            && hosts.Find(worker.HostId) is not { IsOnline: true })
        {
            return new(RunPhase.Failed, RunFailure.Unreachable, "The host disconnected while the run was queued.");
        }

        return run.Phase == RunPhase.Running && run.Silence > TimeSpan.FromSeconds(options.SilentSeconds)
            ? new(RunPhase.Failed, RunFailure.Agent, "The agent has reported nothing for too long.")
            : null;
    }

    /// <summary>Records how a node ended its work and decides what happens to the sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="job">The work on it.</param>
    /// <param name="end">How it ended.</param>
    private void Close(SubTaskState task, SubTaskJob job, PhaseChange end)
    {
        _ = Capture(job.Run, task.Worker!, finished: true);
        task.IsUsageRetry = end.Failure == RunFailure.UsageLimit;
        if (task.IsUsageRetry)
        {
            hosts.Find(task.Worker!.HostId)?.RecordOutcome(task.Worker.InstallationId, end.Failure);
            task.RecoveryContext = ConversationContext.LimitHistory($"{task.RecoveryContext}\n{ConversationContext.Progress(job.GetResult())}");
        }

        _ = _active.Remove(task);
        if (end.Phase == RunPhase.Completed)
        {
            task.Phase = SubTaskPhase.Done;
            task.Result = job.GetResult();
        }
        else
        {
            Retry(task, end);
            var next = task.Phase == SubTaskPhase.Pending ? " Another node takes over." : string.Empty;
            log.SetPhase(job.Lane, new(RunPhase.Failed, end.Failure, end.Message + next));
        }

        job.Dispose();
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
            task.OpenSince ??= timeProvider.GetTimestamp();
            TryAssign(task);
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

    /// <summary>Reserves capacity or returns an impossible estimate to the planner.</summary>
    /// <param name="task">The next unblocked step.</param>
    private void TryAssign(SubTaskState task)
    {
        if (hosts.Workers.Reserve(() => Pick(task)) is { } slot)
        {
            try
            {
                Start(task, slot);
            }
            catch
            {
                slot.Dispose();
                throw;
            }
        }
        else if (!state.ListWorkers().Exists(worker => HasTime(task, worker)))
        {
            GiveUp(task, "No selected node has enough scheduled time. Split the work into shorter steps or ask for a wider availability window.");
        }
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

            var score = IsFree(worker, host) ? Score(task, worker, host) : double.MaxValue;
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

        return IsWorthWaiting(task, best) ? null : best;
    }

    /// <summary>Checks whether a busy node has more of the skills and MCP servers, so that it is worth a wait, but not forever.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="free">The best node that is free, if any.</param>
    /// <returns>Whether the sub-task waits.</returns>
    private bool IsWorthWaiting(SubTaskState task, NodeProfile? free)
    {
        var missing = free is null ? 0 : CountMissing(task, free, hosts.Find(free.HostId)!);
        if (missing == 0 || timeProvider.GetElapsedTime(task.OpenSince!.Value) >= TimeSpan.FromSeconds(options.QueuedSeconds))
        {
            return false;
        }

        foreach (var other in state.ListWorkers())
        {
            if (MayHaveMore(task, other, missing))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether a node lacks fewer skills and MCP servers. One that is still being checked may turn out to have all.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <param name="missing">How many the best free node lacks.</param>
    /// <returns>Whether it lacks fewer.</returns>
    private bool MayHaveMore(SubTaskState task, NodeProfile worker, int missing) => FindReady(task, worker) is { } host
        ? CountMissing(task, worker, host) < missing
        : hosts.Find(worker.HostId)?.IsChecking(worker.InstallationId) == true && HasTime(task, worker);

    /// <summary>Checks the estimate again for every assignment, including retries and preferred nodes.</summary>
    /// <param name="task">The planned work.</param>
    /// <param name="worker">The candidate.</param>
    /// <returns>Whether the work still fits.</returns>
    private bool HasTime(SubTaskState task, NodeProfile worker)
    {
        var now = timeProvider.GetUtcNow();
        return task.StartBy(worker, now) is not { } deadline || now <= deadline;
    }

    /// <summary>Finds the host of a node that may work on a sub-task.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <returns>The host, or <see langword="null"/> when the node is not ready or has failed at the sub-task.</returns>
    private PeerHost? FindReady(SubTaskState task, NodeProfile worker)
    {
        var host = hosts.Find(worker.HostId);
        return host?.DescribeProblem(worker.InstallationId).Length == 0 && !task.Excluded.Exists(worker.IsSameNode) && HasTime(task, worker) && task.CanRetryOn(worker, state) ? host : null;
    }

    /// <summary>Checks whether a node has room.</summary>
    /// <param name="worker">The node.</param>
    /// <param name="host">Its host.</param>
    /// <returns>Whether it has.</returns>
    private bool IsFree(NodeProfile worker, PeerHost host)
    {
        var status = host.View.Status;
        return hosts.Workers.Load(worker, status).Occupied < status.Capacity;
    }

    /// <summary>Rates a node for a sub-task. Lower is better.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="worker">The node.</param>
    /// <param name="host">Its host.</param>
    /// <returns>The rating.</returns>
    private double Score(SubTaskState task, NodeProfile worker, PeerHost host)
    {
        const double MissingTool = 2000;
        const double OwnNode = 1000;
        const double FullLoad = 100;
        var status = host.View.Status;
        var (occupied, assigned) = hosts.Workers.Load(worker, status);
        var score = (status.CpuPercent / FullLoad) + ((double)occupied / Math.Max(1, status.Capacity));
        score += worker.IsSameNode(state.Leader) ? OwnNode : 0;
        score += CountMissing(task, worker, host) * MissingTool;
        return score + (assigned * FullLoad);
    }

    /// <summary>Starts a sub-task on a node.</summary>
    /// <param name="task">The sub-task.</param>
    /// <param name="slot">The reserved worker.</param>
    private void Start(SubTaskState task, WorkerPool.Slot slot)
    {
        var worker = slot.Worker;
        var host = hosts.Find(worker.HostId)!;
        task.RunId = Guid.NewGuid();
        if (task.UseLowerCostModel && task.Failures == 0 && !worker.IsSameNode(state.Leader))
        {
            worker = WorkerModel.ForRoutineWork(worker, host.FindAgent(worker.InstallationId));
        }

        task.Worker = worker;
        task.Phase = SubTaskPhase.Running;
        task.Commit = string.Empty;
        var lane = OpenLane(task, worker);
        foreach (var tool in ToolFamily.Distinct(task.Tools))
        {
            if (!HasTool(host.FindAgent(worker.InstallationId), tool))
            {
                log.Activity(lane, new("Skipped", $"{worker.Name} does not have {tool}."));
            }
        }

        var request = CreateRequest(task, worker);
        var job = new SubTaskJob(task, host, log, lane, Project, timeProvider) { Memory = request.SharedMemory ? state.Memory : null, Slot = slot };
        _active.Add(task, job);
        save();
        job.Start(request, files);
    }

    /// <summary>Explains whether workers are active or waiting for an eligible node.</summary>
    /// <param name="open">The current unfinished worker count.</param>
    /// <returns>The status shown in the Master.</returns>
    private PhaseChange WaitingStatus(int open)
    {
        var full = FindFull();
        if (full.Length > 0)
        {
            return new(RunPhase.Queued, RunFailure.DiskFull, $"{full} has no disk space left and no other node is ready. The task goes on when there is room again.");
        }

        return _active.Count == 0
            ? new(RunPhase.Queued, RunFailure.None, "Waiting for an eligible node to have capacity.")
            : new(RunPhase.Running, RunFailure.None, $"Waiting for {open} sub-task{(open == 1 ? string.Empty : "s")}.");
    }

    /// <summary>Collects completed work and verifies its usage before dispatching another attempt.</summary>
    /// <returns>Whether work may be assigned.</returns>
    private bool CheckBeforeAssign()
    {
        Check();
        CheckBudget(null);
        return !state.IsPaused;
    }

    /// <summary>Captures provider reports before checking policy on the active orchestrator.</summary>
    /// <param name="leader">The current leader turn.</param>
    private void CheckBudget(RemoteRun? leader)
    {
        var changed = false;
        foreach (var (task, job) in _active)
        {
            changed |= Capture(job.Run, task.Worker!, job.Run?.Completion.IsCompleted == true);
        }

        if (leader is not null)
        {
            changed |= Capture(leader, state.Leader, leader.Completion.IsCompleted);
        }

        var summary = TaskUsage.Describe(state.Usage, state.Request.Budget, id => hosts.Find(id)?.Member.Name ?? id.ToString("N"));
        if (changed || summary != _usageSummary)
        {
            _usageSummary = summary;
            log.Activity(0, new(RunActivity.TaskUsage, summary) { Samples = SnapshotUsage() });
        }

        changed |= ApplyBudgetDecision();

        if (changed)
        {
            save();
        }
    }

    /// <summary>Captures only attribution and counters, without task prompts or session data.</summary>
    /// <returns>One entry per physical attempt across the task.</returns>
    private UsageSample[] SnapshotUsage()
    {
        var project = state.Request.Project;
        var samples = new UsageSample[state.Usage.Count];
        for (var index = 0; index < samples.Length; index++)
        {
            var entry = state.Usage[index];
            samples[index] = new(
                entry.RunId,
                entry.HostId,
                UsageHost(entry.HostId),
                entry.InstallationId,
                entry.AgentName,
                entry.Model,
                project?.Id ?? Guid.Empty,
                project?.Name ?? string.Empty,
                entry.Started,
                entry.Reported,
                entry.Usage?.InputTokens,
                entry.Usage?.OutputTokens,
                entry.Usage?.CachedInputTokens,
                entry.IsFinished);
        }

        return samples;
    }

    /// <summary>Names an executing host even after it disconnects.</summary>
    /// <param name="id">Host identity.</param>
    /// <returns>Last known name or stable identifier.</returns>
    private string UsageHost(Guid id) => hosts.Find(id)?.Member.Name ?? id.ToString("N");

    /// <summary>Updates pause and warning state from the configured limits.</summary>
    /// <returns>Whether policy state changed.</returns>
    private bool ApplyBudgetDecision()
    {
        var changed = false;
        var (pause, warning) = TaskUsage.Evaluate(state.Usage, state.Request.Budget, timeProvider.GetUtcNow());
        if (pause.Length > 0 && !state.IsPaused)
        {
            state.BudgetPause = pause;
            state.Pause.Set(true);
            changed = true;
        }

        if (pause.Length == 0 && !state.IsPaused && state.BudgetPause.Length > 0)
        {
            state.BudgetPause = string.Empty;
            changed = true;
        }

        if (warning.Length > 0 && !state.BudgetWarned)
        {
            state.BudgetWarned = true;
            log.Activity(0, new("Budget warning", warning));
            changed = true;
        }

        return changed;
    }

    /// <summary>Retains the last available cumulative report of a physical attempt.</summary>
    /// <param name="run">The run once attached.</param>
    /// <param name="node">The node that performed it.</param>
    /// <param name="finished">Whether it has ended.</param>
    /// <returns>Whether the durable ledger changed.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Capture(RemoteRun? run, NodeProfile node, bool finished) => run is not null
        && (finished || run.Phase != RunPhase.Queued || run.ReportedUsage is not null)
        && TaskUsage.Record(state.Usage, run.Request.RunId, node, timeProvider.GetUtcNow(), run.ReportedUsage, finished);
}
