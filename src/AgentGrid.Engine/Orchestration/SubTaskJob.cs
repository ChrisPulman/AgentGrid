// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Carries one sub-task to a node: prepares the node, follows the run and brings the changes back.</summary>
/// <param name="task">The sub-task.</param>
/// <param name="host">The host of the node.</param>
/// <param name="log">The events of the task.</param>
/// <param name="lane">The lane of the attempt.</param>
/// <param name="project">The project, or <see langword="null"/> when nodes work in shared folders.</param>
/// <param name="timeProvider">Measures the time.</param>
internal sealed class SubTaskJob(
    SubTaskState task,
    PeerHost host,
    RunLog log,
    int lane,
    ProjectExchange? project,
    TimeProvider timeProvider) : IDisposable
{
    /// <summary>How often to try to bring the changes back.</summary>
    private const int MaxAttempts = 12;

    /// <summary>The time between two attempts.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>Stops the job.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The run, once the node is prepared.</summary>
    private volatile RemoteRun? _run;

    /// <summary>What happened to the project.</summary>
    private string _note = string.Empty;

    /// <summary>Gets the reservation shared with other active tasks.</summary>
    public required WorkerPool.Slot Slot { get; init; }

    /// <summary>Gets the lane.</summary>
    public int Lane => lane;

    /// <summary>Gets the leader's memory authority for this delegation.</summary>
    public TaskMemory? Memory { get; init; }

    /// <summary>Gets the run, or <see langword="null"/> while the node is prepared.</summary>
    public RemoteRun? Run => _run;

    /// <summary>Gets how the job ends.</summary>
    public Task<PhaseChange> Completion { get; private set; } = Task.FromResult(default(PhaseChange));

    /// <inheritdoc/>
    public void Dispose()
    {
        // The node goes on. After a restart the orchestrator finds the run again.
        Slot.Dispose();
        _stop.Cancel();
        host.Release(task.RunId);
        _run?.Dispose();
        _stop.Dispose();
    }

    /// <summary>Requests a pause or resume once the worker is attached.</summary>
    /// <param name="paused">Whether to hold this run.</param>
    /// <returns>Whether the worker is paused or no longer working.</returns>
    internal bool SetPaused(bool paused)
    {
        if (Completion.IsCompleted)
        {
            return true;
        }

        if (_run is not { } run || run.Completion.IsCompleted)
        {
            // Wait until the project has finished transferring in either direction.
            return false;
        }

        if (!paused || (host.IsOnline && run.Phase is not (RunPhase.Paused or RunPhase.Pausing)))
        {
            host.SetPaused(task.RunId, paused);
        }

        return run.Phase == RunPhase.Paused;
    }

    /// <summary>Starts the sub-task on the node.</summary>
    /// <param name="request">The run.</param>
    /// <param name="files">The files of this host.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Start(RunRequest request, FileStore files) => Completion = WatchAsync(StartAsync(request, files, _stop.Token));

    /// <summary>Follows a run that an earlier orchestrator started.</summary>
    /// <param name="request">The run.</param>
    internal void Follow(RunRequest request)
    {
        var run = new RemoteRun(request, log, lane, timeProvider) { IsWorker = true, IsAdopted = true, MemoryCall = Memory?.Bind(request, _stop.Token) };
        _run = run;
        host.Follow(run);
        Slot.Submitted();
        Completion = WatchAsync(FinishAsync(run, _stop.Token));
    }

    /// <summary>Stops the sub-task on the node.</summary>
    internal void Stop()
    {
        _ = _stop.CancelAsync();
        host.Abandon(task.RunId);
    }

    /// <summary>Gets what the node answered.</summary>
    /// <returns>The answer and what happened to the project.</returns>
    internal string GetResult()
    {
        var answer = _run?.GetAnswer() ?? string.Empty;
        return _note.Length == 0 ? answer : $"{answer}{Environment.NewLine}{Environment.NewLine}{_note}";
    }

    /// <summary>Turns the ways a job can break into a phase.</summary>
    /// <param name="work">The job.</param>
    /// <returns>How it ended.</returns>
    private async Task<PhaseChange> WatchAsync(Task<PhaseChange> work)
    {
        try
        {
            return await work.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(RunPhase.Cancelled);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or UnauthorizedAccessException or FileNotFoundException)
        {
            return new(RunPhase.Failed, RunFailure.Agent, exception.Message);
        }
        catch (IOException exception)
        {
            return new(RunPhase.Failed, RunFailure.Unreachable, exception.Message);
        }
        finally
        {
            await (project?.ForgetAsync(task.RunId) ?? Task.CompletedTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Prepares the node and starts the run.</summary>
    /// <param name="request">The run.</param>
    /// <param name="files">The files of this host.</param>
    /// <param name="cancellationToken">Stops the job.</param>
    /// <returns>How it ended.</returns>
    private async Task<PhaseChange> StartAsync(RunRequest request, FileStore files, CancellationToken cancellationToken)
    {
        // The board remembers the job before anything can end it.
        await Task.Yield();
        foreach (var attachment in request.Attachments)
        {
            await using var content = files.Open(attachment.Hash);
            await HostCalls.UploadAsync(host.Calls, attachment.Hash, content, cancellationToken).ConfigureAwait(false);
        }

        if (project is not null)
        {
            log.SetPhase(lane, new(RunPhase.Starting, RunFailure.None, "Copying the project."));
            task.Commit = await project.SendAsync(host, task.RunId, cancellationToken).ConfigureAwait(false);
            request = project.Extend(request, task.Commit);
        }

        var run = new RemoteRun(request, log, lane, timeProvider) { IsWorker = true, MemoryCall = Memory?.Bind(request, cancellationToken) };
        _run = run;
        var submitted = host.Start(run);
        Slot.Submitted();
        return submitted
            ? await FinishAsync(run, cancellationToken).ConfigureAwait(false)
            : new(RunPhase.Failed, RunFailure.Unreachable, "The host was lost.");
    }

    /// <summary>Brings the changes back. The work is done, so a lost connection is worth some patience.</summary>
    /// <param name="exchange">The project.</param>
    /// <param name="cancellationToken">Stops the job.</param>
    /// <returns>What changed.</returns>
    private async Task<string> CollectAsync(ProjectExchange exchange, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt < MaxAttempts; attempt++)
        {
            try
            {
                return await exchange.CollectAsync(host, task, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                await Task.Delay(RetryDelay, timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }

        return await exchange.CollectAsync(host, task, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits for the run and brings its changes back.</summary>
    /// <param name="run">The run.</param>
    /// <param name="cancellationToken">Stops the job.</param>
    /// <returns>How it ended.</returns>
    private async Task<PhaseChange> FinishAsync(RemoteRun run, CancellationToken cancellationToken)
    {
        var end = await run.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        if ((end.Phase == RunPhase.Completed || end.Failure == RunFailure.UsageLimit) && project is not null && task.Commit.Length > 0)
        {
            _note = await CollectAsync(project, cancellationToken).ConfigureAwait(false);
            log.Activity(lane, new("Project", _note));
        }

        host.Forget(run.Request.RunId);
        return end;
    }
}
