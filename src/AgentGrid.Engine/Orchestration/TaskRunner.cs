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
internal sealed partial class TaskRunner(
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

    /// <summary>The questions to the user.</summary>
    private readonly QuestionBoard _questions = new(state, log, save);

    /// <summary>Indexes this run's local backups for deletion after recent-task eviction.</summary>
    private Action<string>? _rememberCheckpointFolder;

    /// <summary>Whether the last turn failed and was tried again.</summary>
    private bool _isRetry;

    /// <summary>Gets the policies bound to this node owner.</summary>
    internal required ProjectPolicies Policies { get; init; }

    /// <summary>Preserves the selected workspace when another account on this computer takes over.</summary>
    /// <param name="task">The task being continued.</param>
    /// <param name="candidate">The selected successor.</param>
    /// <returns>Whether the successor retains the workspace or uses an existing cross-host handoff.</returns>
    internal static bool CanContinueWorkspace(TaskState task, NodeProfile candidate) =>
        candidate.HostId != task.Leader.HostId
        || (candidate.Permission <= task.Leader.Permission
            && string.Equals(
                Path.TrimEndingDirectorySeparator(task.FindFolder(candidate)).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar),
                Path.TrimEndingDirectorySeparator(task.FindFolder(task.Leader)).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>Works until the task is complete.</summary>
    /// <param name="reason">Gets why the work was stopped.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="rememberCheckpointFolder">Records local backup locations for this run.</param>
    /// <returns>A task that ends with the work.</returns>
    /// <exception cref="IOException">A required memory store could not be opened or transferred.</exception>
    internal async Task RunAsync(Func<TaskEnd> reason, CancellationToken cancellationToken, Action<string>? rememberCheckpointFolder = null)
    {
        _rememberCheckpointFolder = rememberCheckpointFolder;
        ProjectExchange? project = null;
        SubTaskBoard? board = null;
        try
        {
            if (state.Request.SharedMemory)
            {
                await PrepareMemoryAsync(cancellationToken).ConfigureAwait(false);
            }

            project = await ProjectExchange.OpenAsync(state, files, Policies, cancellationToken).ConfigureAwait(false);
            _writer.HasCopies = project is not null;
            board = new(state, log, hosts, options, files, timeProvider, save) { Project = project };

            // From here on the task survives a restart of the host.
            save();
            log.SetPhase(0, new(RunPhase.Starting, RunFailure.None, "Looking for nodes."));
            await hosts.SettleAsync(cancellationToken).ConfigureAwait(false);
            board.Adopt();
            save();
            _questions.Resume();
            var end = await LeadAsync(board, cancellationToken).ConfigureAwait(false);
            Finish(end);
        }
        catch (OperationCanceledException)
        {
            Stop(board, reason());
        }
        catch (IOException exception) when (state.Request.SharedMemory && state.MemorySnapshot is null)
        {
            board?.StopAll();
            Finish(new(RunPhase.Failed, RunFailure.Refused, exception.Message));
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

    /// <summary>Validates managed settings before installing or starting the memory service.</summary>
    /// <param name="token">Task lifetime.</param>
    /// <returns>The completed memory setup.</returns>
    /// <exception cref="IOException">The policy or service is unavailable.</exception>
    private async Task PrepareMemoryAsync(CancellationToken token)
    {
        var report = await Policies.Management.InspectAsync(state.Request.Project?.Id ?? Guid.Empty, state.ProjectFolder, token).ConfigureAwait(false);
        if (!report.Success || Array.Exists(report.Settings, static item => item.Name == Managed.ManagedRules.Memory && item.Value == bool.FalseString))
        {
            throw new IOException(report.Success ? "Shared memory is disabled by managed settings." : report.Status);
        }

        save();
        if (state.Memory is not { } memory)
        {
            throw new IOException("The shared memory owner is unavailable. Reconnect to the original orchestrator.");
        }

        log.Activity(0, new("ReactiveMemory", $"Preparing the private memory server on {state.Leader.Name}. First use downloads the pinned tool and runtime."));
        _ = await memory.ExecuteAsync("status", string.Empty, "Leader", token).ConfigureAwait(false);
        log.Activity(0, new("ReactiveMemory", $"Shared task memory ready on {state.Leader.Name}."));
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
            if (board.PendingInquiry is { } pending)
            {
                await ConsultAsync(board, pending.Question, pending.Assignment, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var reading = ReadUserAsync(cancellationToken);
            await board.WaitForWorkAsync(reading, null, cancellationToken).ConfigureAwait(false);
            if (!await reading.ConfigureAwait(false))
            {
                return new(RunPhase.Completed);
            }

            var (end, answer) = await RunTurnAsync(board, cancellationToken).ConfigureAwait(false);
            if (end.Phase == RunPhase.Completed)
            {
                _isRetry = false;
                if (!ReadPlan(answer, board) && Close(end, answer) is { } result)
                {
                    return result;
                }
            }
            else if (end.Phase == RunPhase.Cancelled && state.Messages.Waiting.Length > 0)
            {
                // The user has steered. The next turn begins with what they wrote.
                _isRetry = false;
            }
            else if (await RecoverAsync(end, cancellationToken).ConfigureAwait(false) is { } failure)
            {
                return failure;
            }
        }
    }

    /// <summary>Waits until the user has answered, and passes on what they have written.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>Whether the orchestrator has something to do. It has nothing when the user does not answer its last questions.</returns>
    private async Task<bool> ReadUserAsync(CancellationToken cancellationToken)
    {
        var isAsked = _questions.HasQuestions;
        var text = isAsked ? await _questions.ReadAsync(cancellationToken).ConfigureAwait(false) : string.Empty;
        var messages = state.Messages.Take();
        state.RememberSteering(messages);
        if (messages.Length > 0)
        {
            text = $"{text}\nThe user writes:\n{string.Join("\n\n", messages)}\n\nFollow this now, and go on with the rest of the task as far as it still applies.";
            text += isAsked ? " Your open questions were closed by this message. Ask again what it does not answer." : string.Empty;
        }

        if (isAsked && text.Length == 0)
        {
            // Results that the orchestrator has not seen still need it.
            if (state.SubTasks.TrueForAll(static task => task.IsReported))
            {
                return !state.Messages.TryClose();
            }

            text = "The user does not want to answer your questions. Decide yourself.";
        }

        if (text.Length > 0)
        {
            state.Note = $"{state.Note}\n{text}".Trim();
            save();
        }

        _questions.StartTurn();
        return true;
    }

    /// <summary>Checks an answer without a plan. It ends the task, unless the user has something to say or the goal is not reached.</summary>
    /// <param name="end">How the turn ended.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>The end of the task, or <see langword="null"/> to go on.</returns>
    private PhaseChange? Close(PhaseChange end, string answer)
    {
        state.Result = answer;
        var question = string.Empty;
        var isReached = !state.Request.IsGoal || GoalReport.IsReached(answer, out question);
        if (question.Length > 0)
        {
            _questions.Add([new("Goal", question, IsMultiple: false, [])]);
        }

        // The answer to a message of the user is not the end while nodes still work.
        if (_questions.HasQuestions || !state.SubTasks.TrueForAll(static task => task.IsClosed))
        {
            state.Turns++;
            save();
            return null;
        }

        if (isReached)
        {
            return state.Messages.TryClose() ? end : null;
        }

        if (state.Turns >= MaxTurns)
        {
            return new(RunPhase.Failed, RunFailure.Agent, $"The goal was not reached after {MaxTurns} turns. Send another message to go on.");
        }

        state.Turns++;
        state.Note = "The goal is not reported as reached. Go on with what is left. If nothing is, check the result and report it as described.";
        save();
        return null;
    }

    /// <summary>Runs one turn of the leader.</summary>
    /// <param name="board">Coordinates the leader and active workers.</param>
    /// <param name="cancellationToken">Stops the turn.</param>
    /// <returns>How the turn ended and what the leader said.</returns>
    private async Task<(PhaseChange End, string Answer)> RunTurnAsync(SubTaskBoard board, CancellationToken cancellationToken)
    {
        await WaitForLeaderAvailabilityAsync(board, cancellationToken).ConfigureAwait(false);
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

        var request = CreateTurnRequest();
        save();
        state.RememberCheckpointText($"\nTurn request\n{request.Prompt}");
        var checkpoint = await BeginCheckpointAsync(cancellationToken).ConfigureAwait(false);
        using var run = new RemoteRun(request, log, 0, timeProvider)
        {
            Before = state.Totals,
            PartWritten = part => _questions.Add(WrittenQuestions.Read(part)),
            MemoryCall = state.Memory?.Bind(request, cancellationToken),
        };
        if (!host.Start(run))
        {
            return (new(RunPhase.Failed, RunFailure.HostCapacity, "This host does not answer itself."), string.Empty);
        }

        try
        {
            var end = await WaitAsync(run, host, board, cancellationToken).ConfigureAwait(false);
            host.RecordOutcome(leader.InstallationId, end.Failure);

            _ = TaskUsage.Record(state.Usage, request.RunId, leader, timeProvider.GetUtcNow(), run.ReportedUsage, finished: true);
            host.Forget(request.RunId);
            state.Totals = new(Math.Max(state.Totals.Seconds, run.Totals.Seconds), run.Totals.Usage == default ? state.Totals.Usage : run.Totals.Usage);
            state.Session = run.Session.Length > 0 ? run.Session : state.Session;
            state.RememberLeaderAnswer(run.GetAnswer());
            state.RememberCheckpointText($"\nTurn answer\n{run.GetAnswer()}");
            save();
            if (end.Phase == RunPhase.Cancelled && run is { HasBegun: true, Session.Length: > 0 })
            {
                NoteRead();
            }

            await CompleteCheckpointAsync(checkpoint, cancellationToken).ConfigureAwait(false);

            return (end, run.GetAnswer());
        }
        catch (OperationCanceledException)
        {
            host.Abandon(request.RunId);
            throw;
        }
    }

    /// <summary>Builds the leader request before capturing the turn.</summary>
    /// <returns>The request for the current leader.</returns>
    private RunRequest CreateTurnRequest()
    {
        using var consent = state.EnterMemoryScope();
        var leader = state.Leader;
        return new(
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
            state.Epoch)
        {
            ProviderCommand = _writer.Command,
            Attachments = [.. state.IsBriefed ? [] : state.Request.Attachments, .. state.SteeringAttachments],
            MasterHostId = state.Request.MasterHostId,
            Device = TaskDeviceRouting.Select(state.EffectiveDevice, leader.HostId, hosts.Find(leader.HostId)?.FindAgent(leader.InstallationId)?.IsHosted == true),
            IsUltracode = leader.IsUltracode,
            ToolProjectId = state.Request.Project?.Id ?? Guid.Empty,
            MemoryBinding = state.Binding,
            SharedMemory = state.Request.SharedMemory,
            AllowCloudMemory = state.Request.AllowCloudMemory,
            StartByUtc = LeaderStartDeadline(leader, timeProvider.GetUtcNow()),
        };
    }

    /// <summary>Seals a turn without treating unsupported capture as an agent failure.</summary>
    /// <param name="checkpoint">The local capture.</param>
    /// <param name="token">Stops capture.</param>
    /// <returns>The operation.</returns>
    private async Task CompleteCheckpointAsync((string Root, Guid Id)? checkpoint, CancellationToken token)
    {
        if (checkpoint is not { } captured)
        {
            return;
        }

        try
        {
            await TurnCheckpoints.CompleteAsync(captured.Root, captured.Id, token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.SetPhase(0, new(RunPhase.Starting, RunFailure.None, $"Turn checkpoint incomplete. {exception.Message}"));
        }
    }

    /// <summary>Captures only a project owned by this host. Remote failover never opens another host's path.</summary>
    /// <param name="token">Stops capture.</param>
    /// <returns>The local checkpoint, or none for an unsupported project.</returns>
    private async Task<(string Root, Guid Id)?> BeginCheckpointAsync(CancellationToken token)
    {
        if (state.Leader.HostId != hosts.SelfId || state.ProjectFolder.Length == 0 || state.CheckpointContextExceeded)
        {
            return null;
        }

        var root = await Repository.FindRootAsync(state.ProjectFolder, token).ConfigureAwait(false);
        if (root.Length == 0)
        {
            return null;
        }

        try
        {
            var history = $"{state.Request.History}\nUser request\n{state.Request.Prompt}\n{state.CheckpointConversation}";
            return (root, await TurnCheckpoints.BeginAsync(root, state.Request.TaskId, history, token, hosts.SelfId, timeProvider, _rememberCheckpointFolder).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log.SetPhase(0, new(RunPhase.Starting, RunFailure.None, $"Turn checkpoint unavailable. {exception.Message}"));
            return null;
        }
    }

    /// <summary>Waits for the end of a turn. A message of the user ends it early, because it can change what the leader does right now.</summary>
    /// <param name="run">The turn.</param>
    /// <param name="host">The leader's host.</param>
    /// <param name="board">Coordinates the leader and active workers.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>How the turn ended.</returns>
    private async Task<PhaseChange> WaitAsync(RemoteRun run, PeerHost host, SubTaskBoard board, CancellationToken cancellationToken)
    {
        await board.WaitForWorkAsync(Task.WhenAny(run.Completion, state.Messages.Arrival), run, cancellationToken).ConfigureAwait(false);
        if (!run.Completion.IsCompleted)
        {
            log.SetPhase(0, new(RunPhase.Running, RunFailure.None, "Takes your message."));
            host.Interrupt(run.Request.RunId);
        }

        // The agent must have ended before its conversation can go on.
        return await run.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Notes that the leader's conversation contains everything up to now.</summary>
    private void NoteRead()
    {
        state.IsBriefed = true;
        state.Note = string.Empty;
        foreach (var task in state.SubTasks)
        {
            task.IsReported |= task.IsClosed;
        }
    }

    /// <summary>Checks whether the leader has handed out work as often as it may. A goal can take longer.</summary>
    /// <returns>Whether it has.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsAtLimit() => state.Request.IsGoal ? state.Turns >= MaxTurns : state.Rounds >= options.MaxRounds;

    /// <summary>Takes the plan from the leader's answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="board">The sub-tasks.</param>
    /// <returns>Whether there is more to do.</returns>
    private bool ReadPlan(string answer, SubTaskBoard board)
    {
        NoteRead();
        var problem = PlanParser.Read(answer, state, out var tasks, out var questions, out var stops);
        board.Stop(stops);
        _questions.Add(questions.Length > 0 ? questions : WrittenQuestions.Read(answer));
        if (!MayDelegate() || (tasks is null && problem.Length == 0 && stops.Length == 0))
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

    /// <summary>Limits delegation to ordinary tasks with rounds remaining.</summary>
    /// <returns>Whether to accept more work.</returns>
    private bool MayDelegate() => state.Request.ExternalClient == Guid.Empty && !IsAtLimit();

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
        if (end.Failure == RunFailure.CredentialRefused)
        {
            return end;
        }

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

        while (FindNext(end.Failure) is { } next)
        {
            if (await SwitchAsync(next, end, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }
        }

        if (IsLost(end.Failure))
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

    /// <summary>Allows the same computer when only the current agent is out of hours or usage.</summary>
    /// <param name="index">The orchestrator.</param>
    /// <param name="failure">Why the leader stops.</param>
    /// <returns>Whether it may.</returns>
    private bool MayFollow(int index, RunFailure failure) =>
        !_failed.Contains(index)
        && (failure is RunFailure.None or RunFailure.UsageLimit || state.Request.Orchestrators[index].HostId != state.Leader.HostId)
        && (failure != RunFailure.UsageLimit || CanContinueWorkspace(state, state.Request.Orchestrators[index]));

    /// <summary>Checks whether no orchestrator can ever go on.</summary>
    /// <param name="failure">Why the leader stops.</param>
    /// <returns>Whether waiting makes no sense.</returns>
    private bool IsLost(RunFailure failure)
    {
        for (var index = 0; index < state.Request.Orchestrators.Length; index++)
        {
            // Usage and disk space come back.
            if (MayFollow(index, failure) || (index == state.Active && !_failed.Contains(index)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds the next orchestrator that is ready.</summary>
    /// <param name="failure">Why the leader stops.</param>
    /// <returns>The orchestrator, or <see langword="null"/>.</returns>
    private int? FindNext(RunFailure failure)
    {
        var orchestrators = state.Request.Orchestrators;
        for (var step = 1; step < orchestrators.Length; step++)
        {
            var index = (state.Active + step) % orchestrators.Length;
            var candidate = orchestrators[index];
            if (MayFollow(index, failure) && CanStartLeader(candidate, timeProvider.GetUtcNow()) && state.CanLead(candidate)
                && hosts.Find(candidate.HostId)?.DescribeProblem(candidate.InstallationId).Length == 0)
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
        TaskMemory? transfer;
        using (state.EnterMemoryScope())
        {
            transfer = state.Request.Orchestrators[next].HostId == hostId ? null : state.Memory;
            if (transfer is null)
            {
                state.SwitchTo(next);
            }
        }

        if (transfer is not null)
        {
            state.MemorySnapshot = await transfer.ReleaseAsync(state.Request.Orchestrators[next].HostId, state.Request.TaskId, cancellationToken).ConfigureAwait(false);
            state.MemoryGeneration++;
            state.SwitchTo(next);
        }

        log.Activity(0, new("New orchestrator", $"{end.Message} {state.Leader.Name} takes over."));
        if (state.Leader.HostId == hostId)
        {
            save();
            return true;
        }

        state.Epoch++;
        save();
        if (state.Request.SharedMemory)
        {
            // Only a positive takeover acknowledgement may end this wait. A timeout could create two writers.
            log.SetPhase(0, new(RunPhase.Paused, RunFailure.None, "Waiting for the selected orchestrator to accept the sealed memory store. Reconnect that host to continue."));
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        }

        await Task.Delay(HandOverTimeout, timeProvider, cancellationToken).ConfigureAwait(false);

        // The other host did not accept, so the task stays here.
        _ = _failed.Add(next);
        state.SwitchTo(previous);
        state.Epoch++;
        save();
        return false;
    }
}
