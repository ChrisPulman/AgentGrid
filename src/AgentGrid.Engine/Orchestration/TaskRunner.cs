// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Leads a task from the user's request to the final answer.</summary>
/// <param name="state">The task.</param>
/// <param name="log">The task's log.</param>
/// <param name="hosts">The hosts.</param>
/// <param name="options">How patient to be.</param>
/// <param name="files">The files that belong to prompts.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="save">Saves the task and sends it to the other orchestrators.</param>
internal sealed class TaskRunner(
    TaskState state,
    RunLog log,
    PeerHosts hosts,
    OrchestratorOptions options,
    FileStore files,
    TimeProvider timeProvider,
    Action save)
{
    /// <summary>The most times the leader is told to go on with a goal. It keeps an agent that never gets there from using up an account.</summary>
    private const int MaxTurns = 100;

    /// <summary>How long to wait before a turn is tried again.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    /// <summary>How long another host may take to accept the task.</summary>
    private static readonly TimeSpan HandOverTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The orchestrators whose agents failed.</summary>
    private readonly HashSet<int> _failed = [];

    /// <summary>Writes the leader's messages.</summary>
    private readonly PromptWriter _writer = new(state, hosts);

    /// <summary>Whether the last turn failed and was tried again.</summary>
    private bool _isRetry;

    /// <summary>Works until the task is complete.</summary>
    /// <param name="reason">Gets why the work was stopped.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends with the work.</returns>
    internal async Task RunAsync(Func<TaskEnd> reason, CancellationToken cancellationToken)
    {
        ProjectExchange? project = null;
        SubTaskBoard? board = null;
        try
        {
            project = await ProjectExchange.OpenAsync(state, files, cancellationToken).ConfigureAwait(false);
            _writer.HasCopies = project is not null;
            board = new(state, log, hosts, options, files, timeProvider, save) { Project = project };

            // From here on the task survives a restart of the host.
            save();
            log.SetPhase(0, new(RunPhase.Starting, RunFailure.None, "Looking for nodes."));
            await hosts.SettleAsync(cancellationToken).ConfigureAwait(false);
            board.Adopt();
            save();
            var end = await LeadAsync(board, cancellationToken).ConfigureAwait(false);
            Finish(end);
        }
        catch (OperationCanceledException)
        {
            Stop(board, reason());
        }
        finally
        {
            board?.Dispose();
            project?.Dispose();
        }
    }

    /// <summary>Finds out what kind of problem keeps the leader from working.</summary>
    /// <param name="host">The leader's host.</param>
    /// <param name="leader">The leader.</param>
    /// <returns>The kind of problem.</returns>
    private static RunFailure Classify(PeerHost host, NodeProfile leader)
    {
        if (host.IsChecking(leader.InstallationId))
        {
            // The host has just started. The leader is ready in a moment.
            return RunFailure.HostCapacity;
        }

        if (host is { IsOnline: true, IsFull: true })
        {
            return RunFailure.DiskFull;
        }

        return host.IsOnline && host.FindAgent(leader.InstallationId) is { IsUsable: true } ? RunFailure.UsageLimit : RunFailure.Agent;
    }

    /// <summary>Ends the task. The outcome is on the disk before anyone hears of it, so a restart cannot lose it.</summary>
    /// <param name="end">How it ended.</param>
    private void Finish(PhaseChange end)
    {
        state.IsFinished = true;
        state.End = end;
        save();
        log.SetPhase(0, end);
    }

    /// <summary>Records why the work was stopped.</summary>
    /// <param name="board">The sub-tasks, or <see langword="null"/> when the project was not open yet.</param>
    /// <param name="reason">Why the work was stopped.</param>
    private void Stop(SubTaskBoard? board, TaskEnd reason)
    {
        if (reason == TaskEnd.TakenOver)
        {
            log.SetPhase(0, new(RunPhase.Cancelled, RunFailure.None, "Another orchestrator took over."));
        }
        else if (reason != TaskEnd.Suspended)
        {
            board?.StopAll();
            Finish(new(RunPhase.Cancelled));
        }
    }

    /// <summary>Alternates between turns of the leader and the work of the nodes.</summary>
    /// <param name="board">The sub-tasks.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>How the task ended.</returns>
    private async Task<PhaseChange> LeadAsync(SubTaskBoard board, CancellationToken cancellationToken)
    {
        while (true)
        {
            await board.RunAsync(cancellationToken).ConfigureAwait(false);
            var (end, answer) = await RunTurnAsync(cancellationToken).ConfigureAwait(false);
            if (end.Phase == RunPhase.Completed)
            {
                _isRetry = false;
                if (!ReadPlan(answer) && await CloseAsync(end, answer, cancellationToken).ConfigureAwait(false) is { } result)
                {
                    return result;
                }
            }
            else if (await RecoverAsync(end, cancellationToken).ConfigureAwait(false) is { } failure)
            {
                return failure;
            }
        }
    }

    /// <summary>Ends the task after an answer without a plan, unless it has a goal that is not reached.</summary>
    /// <param name="end">How the turn ended.</param>
    /// <param name="answer">The answer.</param>
    /// <param name="cancellationToken">Stops the task.</param>
    /// <returns>How the task ends, or <see langword="null"/> when it goes on.</returns>
    private async Task<PhaseChange?> CloseAsync(PhaseChange end, string answer, CancellationToken cancellationToken)
    {
        state.Result = answer;
        var question = string.Empty;
        if (!state.Request.IsGoal || GoalReport.IsReached(answer, out question))
        {
            return end;
        }

        if (state.Turns >= MaxTurns)
        {
            return new(RunPhase.Failed, RunFailure.Agent, $"The goal was not reached after {MaxTurns} turns. Send another message to go on.");
        }

        state.Turns++;
        state.Note = "The goal is not reported as reached. Go on with what is left. If nothing is, check the result and report it as described.";
        if (question.Length > 0)
        {
            var asked = new RunQuestion(new("Goal", question), [new("Goal", question, IsMultiple: false, [])]);
            var reply = await log.AskAsync(0, asked, out _).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!reply.IsAllowed)
            {
                return end;
            }

            state.Note = $"The user answers: {reply.GetText(0)}\nGo on until the goal is reached.";
        }

        save();
        return null;
    }

    /// <summary>Runs one turn of the leader.</summary>
    /// <param name="cancellationToken">Stops the turn.</param>
    /// <returns>How the turn ended and what the leader said.</returns>
    private async Task<(PhaseChange End, string Answer)> RunTurnAsync(CancellationToken cancellationToken)
    {
        var leader = state.Leader;
        var host = hosts.Find(leader.HostId)!;
        if (!state.CanLead(leader))
        {
            return (new(RunPhase.Failed, RunFailure.Refused, $"The project {state.Request.Project?.Name} is not on {host.Member.Name}."), string.Empty);
        }

        var problem = host.DescribeProblem(leader.InstallationId);
        if (problem.Length > 0)
        {
            return (new(RunPhase.Failed, Classify(host, leader), $"{leader.Name}: {problem}."), string.Empty);
        }

        var request = new RunRequest(
            Guid.NewGuid(),
            leader.InstallationId,
            leader.Name,
            leader.Model,
            leader.Effort,
            leader.Permission,
            state.FindFolder(leader),
            _writer.WriteInstructions(),
            _writer.WriteTurn(),
            state.Session,
            state.Request.TaskId,
            state.Epoch) { Attachments = state.IsBriefed ? [] : state.Request.Attachments, MasterHostId = state.Request.MasterHostId, IsUltracode = leader.IsUltracode };
        using var run = new RemoteRun(request, log, 0, timeProvider) { Before = state.Totals };
        if (!host.Start(run))
        {
            return (new(RunPhase.Failed, RunFailure.HostCapacity, "This host does not answer itself."), string.Empty);
        }

        try
        {
            var end = await run.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
            host.Forget(request.RunId);
            state.Totals = new(Math.Max(state.Totals.Seconds, run.Totals.Seconds), run.Totals.Usage == default ? state.Totals.Usage : run.Totals.Usage);
            state.Session = run.Session.Length > 0 ? run.Session : state.Session;
            return (end, run.GetAnswer());
        }
        catch (OperationCanceledException)
        {
            host.Abandon(request.RunId);
            throw;
        }
    }

    /// <summary>Checks whether the leader has handed out work as often as it may. A goal can take longer.</summary>
    /// <returns>Whether it has.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsAtLimit() => state.Request.IsGoal ? state.Turns >= MaxTurns : state.Rounds >= options.MaxRounds;

    /// <summary>Takes the plan from the leader's answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>Whether there is more to do.</returns>
    private bool ReadPlan(string answer)
    {
        state.IsBriefed = true;
        state.Note = string.Empty;
        foreach (var task in state.SubTasks)
        {
            task.IsReported |= task.IsClosed;
        }

        var problem = PlanParser.Read(answer, state, out var tasks);
        if (IsAtLimit() || (tasks is null && problem.Length == 0))
        {
            return false;
        }

        state.Rounds++;
        state.Turns++;
        state.Note = problem.Length > 0 ? $"{problem} Send the corrected block." : string.Empty;
        state.SubTasks.AddRange(tasks ?? []);
        if (!state.Request.IsGoal && IsAtLimit())
        {
            state.Note = "This was the last time you could hand out work. Complete the task yourself now and answer the user.";
        }

        save();
        return true;
    }

    /// <summary>Checks whether the same orchestrator tries a turn again.</summary>
    /// <param name="failure">Why it failed.</param>
    /// <returns>Whether it does.</returns>
    private bool MayRepeat(RunFailure failure) => failure switch
    {
        RunFailure.HostCapacity => true,
        RunFailure.UsageLimit or RunFailure.Refused or RunFailure.DiskFull => false,
        _ => !_isRetry,
    };

    /// <summary>Continues after a failed turn, with this or another orchestrator.</summary>
    /// <param name="end">How the turn ended.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>How the task ends when no orchestrator is left, or <see langword="null"/> to go on.</returns>
    private async Task<PhaseChange?> RecoverAsync(PhaseChange end, CancellationToken cancellationToken)
    {
        if (MayRepeat(end.Failure))
        {
            // A busy host gets better, and an agent that crashed gets one more chance.
            _isRetry = end.Failure != RunFailure.HostCapacity;
            log.SetPhase(0, new(RunPhase.Queued, end.Failure, end.Message));
            await Task.Delay(RetryDelay, timeProvider, cancellationToken).ConfigureAwait(false);
            return null;
        }

        _isRetry = false;
        if (end.Failure is not (RunFailure.UsageLimit or RunFailure.DiskFull))
        {
            _ = _failed.Add(state.Active);
        }

        while (FindNext() is { } next)
        {
            if (await SwitchAsync(next, end, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }

        if (_failed.Count == state.Request.Orchestrators.Length)
        {
            return end;
        }

        await RestAsync(end, cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>Waits a moment because no orchestrator is ready.</summary>
    /// <param name="end">Why the last one stopped.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when it is time to look again.</returns>
    private Task RestAsync(PhaseChange end, CancellationToken cancellationToken)
    {
        var fate = end.Failure == RunFailure.DiskFull ? "is paused until there is room again" : "waits";
        log.SetPhase(0, new(RunPhase.Queued, end.Failure, $"{end.Message} No other orchestrator is ready, so the task {fate}."));
        return Task.Delay(RetryDelay, timeProvider, cancellationToken);
    }

    /// <summary>Finds the next orchestrator that is ready.</summary>
    /// <returns>The orchestrator, or <see langword="null"/>.</returns>
    private int? FindNext()
    {
        var orchestrators = state.Request.Orchestrators;
        for (var step = 1; step < orchestrators.Length; step++)
        {
            var index = (state.Active + step) % orchestrators.Length;
            var candidate = orchestrators[index];
            if (!_failed.Contains(index) && state.CanLead(candidate) && hosts.Find(candidate.HostId)?.DescribeProblem(candidate.InstallationId).Length == 0)
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>Gives the task to another orchestrator.</summary>
    /// <param name="next">The orchestrator.</param>
    /// <param name="end">Why the current one stops.</param>
    /// <param name="cancellationToken">Ends the wait when the other host has accepted the task.</param>
    /// <returns>Whether this host goes on with the task.</returns>
    private async Task<bool> SwitchAsync(int next, PhaseChange end, CancellationToken cancellationToken)
    {
        var hostId = state.Leader.HostId;
        var previous = state.Active;
        state.SwitchTo(next);
        log.Activity(0, new("New orchestrator", $"{end.Message} {state.Leader.Name} takes over."));
        if (state.Leader.HostId == hostId)
        {
            save();
            return true;
        }

        state.Epoch++;
        save();
        await Task.Delay(HandOverTimeout, timeProvider, cancellationToken).ConfigureAwait(false);

        // The other host did not accept, so the task stays here.
        _ = _failed.Add(next);
        state.SwitchTo(previous);
        state.Epoch++;
        save();
        return false;
    }
}
