// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Resources;
using AgentGrid.Engine.Runs;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how runs are started and stopped as the load of the host changes.</summary>
internal sealed class SchedulerTests
{
    /// <summary>The processors of the pretend host.</summary>
    private const int Processors = 8;

    /// <summary>Allows four agents and keeps 1000 megabytes free.</summary>
    private static readonly NodeLimits _limits = new(4, 90, 1000, 100, PermissionLevel.Full);

    /// <summary>A host with plenty of memory.</summary>
    private static readonly HostLoad _calm = new(0, long.MaxValue, long.MaxValue / 2);

    /// <summary>A host with almost no memory left.</summary>
    private static readonly HostLoad _critical = new(0, long.MaxValue, 1024);

    /// <summary>How long the scheduler waits before it stops a run.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(11);

    /// <summary>A waiting run cannot start when capacity returns too late for its window.</summary>
    /// <returns>The queue check.</returns>
    [Test]
    internal async Task ExpiredAssignmentDoesNotLaunch()
    {
        var time = new ManualTime();
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, time, Processors);
        using var follower = new FrameSender(Stream.Null);
        var id = Guid.NewGuid();
        scheduler.Submit(
            new(id, "a", "b", string.Empty, string.Empty, PermissionLevel.Full, Path.GetTempPath(), string.Empty, "go", string.Empty, Guid.NewGuid(), 1)
            {
                StartByUtc = time.GetUtcNow().AddMinutes(1),
            },
            follower);
        time.Advance(TimeSpan.FromHours(1));
        scheduler.SetLoad(_calm);
        await Assert.That(Phase(scheduler, id)).IsEqualTo(RunPhase.Failed);
        await Assert.That(scheduler.Find(id)!.StopReason.Failure).IsEqualTo(RunFailure.HostCapacity);
    }

    /// <summary>When memory stays critically short, the newest run is stopped and says why.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewestRunStopsWhenMemoryRunsOut()
    {
        var time = new ManualTime();
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, time, Processors);
        using var follower = new FrameSender(Stream.Null);
        var first = Submit(scheduler, follower, Guid.Empty, 0);
        var second = Submit(scheduler, follower, Guid.Empty, 0);
        scheduler.SetLoad(_calm);

        // Dispatch order does not guarantee the two drivers finish starting in order.
        await Wait.UntilAsync(() => Phase(scheduler, first) == RunPhase.Running && Phase(scheduler, second) == RunPhase.Running);

        scheduler.SetLoad(_critical);
        await Assert.That(Phase(scheduler, second)).IsEqualTo(RunPhase.Running);
        time.Advance(_patience);
        scheduler.SetLoad(_critical);

        await Wait.UntilAsync(() => Phase(scheduler, second) == RunPhase.Failed);
        await Assert.That(scheduler.Find(second)!.StopReason.Failure).IsEqualTo(RunFailure.HostCapacity);
        await Assert.That(Phase(scheduler, first)).IsEqualTo(RunPhase.Running);
    }

    /// <summary>The work of the user at this computer starts although it is busy, up to the agents at a time, and is never stopped for memory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnWorkIsNotHeldBack()
    {
        var time = new ManualTime();
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits with { MaxAgents = 1 }, time, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_critical);
        var foreign = Submit(scheduler, follower, Guid.Empty, 0);
        var own = Submit(scheduler, follower, Guid.Empty, 0, Guid.NewGuid());
        var next = Submit(scheduler, follower, Guid.Empty, 0, Guid.NewGuid());
        await Wait.UntilAsync(() => Phase(scheduler, own) == RunPhase.Running);

        time.Advance(_patience);
        scheduler.SetLoad(_critical);
        await Assert.That(Phase(scheduler, own)).IsEqualTo(RunPhase.Running);
        await Assert.That(Phase(scheduler, foreign)).IsEqualTo(RunPhase.Queued);
        await Assert.That(Phase(scheduler, next)).IsEqualTo(RunPhase.Queued);

        scheduler.Cancel(own);
        await Wait.UntilAsync(() => Phase(scheduler, next) == RunPhase.Running);
        await Assert.That(Phase(scheduler, foreign)).IsEqualTo(RunPhase.Queued);
    }

    /// <summary>Tasks started locally must wait for CPU and memory just like remote work.</summary>
    /// <param name="memory">Whether memory or CPU is exhausted.</param>
    /// <returns>The pressure and recovery checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task LocalTaskWaitsForCapacity(bool memory)
    {
        var clock = new ManualTime();
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, clock, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(memory ? _critical : _calm with { CpuPercent = _limits.MaxCpuPercent });
        var id = Submit(scheduler, follower, Guid.NewGuid(), 0, Guid.NewGuid());
        clock.Advance(_patience);
        await Assert.That(Phase(scheduler, id)).IsEqualTo(RunPhase.Queued);
        scheduler.SetLoad(_calm);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Running);
        scheduler.Cancel(id);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Cancelled);
    }

    /// <summary>An orchestrator that was replaced cannot start more work.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplacedOrchestratorIsRefused()
    {
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        var task = Guid.NewGuid();

        var current = Submit(scheduler, follower, task, 1);
        var old = Submit(scheduler, follower, task, 0);

        await Assert.That(Phase(scheduler, current)).IsEqualTo(RunPhase.Queued);
        await Assert.That(Phase(scheduler, old)).IsEqualTo(RunPhase.Failed);
    }

    /// <summary>Only a quiescent task can be restored after updating the local node.</summary>
    /// <returns>The update gate assertions.</returns>
    [Test]
    internal async Task UpdateAfterTaskPause()
    {
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        var owner = Guid.NewGuid();
        var run = Submit(scheduler, follower, Guid.NewGuid(), 0, owner);
        await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();
        scheduler.SetPaused(run, true);
        await Assert.That(Phase(scheduler, run)).IsEqualTo(RunPhase.Paused);
        scheduler.SetPaused(run, false);
        await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();
        scheduler.SetPaused(run, true);
        await Assert.That(scheduler.TryHold(isNow: false)).IsTrue();
    }

    /// <summary>The last provider must release its resources before the paused task permits an update.</summary>
    /// <returns>The update gate assertions.</returns>
    [Test]
    internal async Task PausingBlocksUpdateUntilCleanup()
    {
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new RunScheduler(
            async run =>
            {
                run.Started();
                await cleanup.Task.ConfigureAwait(false);
            },
            static _ => { },
            _limits,
            TimeProvider.System,
            Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var run = Submit(scheduler, follower, Guid.NewGuid(), 0, Guid.NewGuid());
        try
        {
            await Wait.UntilAsync(() => Phase(scheduler, run) == RunPhase.Running);
            scheduler.SetPaused(run, true);
            await Assert.That(Phase(scheduler, run)).IsEqualTo(RunPhase.Pausing);
            await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();
        }
        finally
        {
            cleanup.SetResult();
        }

        await Wait.UntilAsync(() => Phase(scheduler, run) == RunPhase.Paused);
        await Assert.That(scheduler.TryHold(isNow: false)).IsTrue();
    }

    /// <summary>Direct local sessions cannot be reconstructed from an orchestrated task.</summary>
    /// <returns>The update gate assertions.</returns>
    [Test]
    internal async Task PausedDirectSessionStillBlocksAutomaticUpdate()
    {
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        var run = Submit(scheduler, follower, Guid.Empty, 0, Guid.NewGuid());
        scheduler.SetPaused(run, true);
        await Wait.UntilAsync(() => Phase(scheduler, run) == RunPhase.Paused);
        await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();
    }

    /// <summary>An update waits for the agents and their results, but not for an answer that nobody gives.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UpdateWaitsForAgents()
    {
        var time = new ManualTime();
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, time, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var run = Submit(scheduler, follower, Guid.Empty, 0);
        await Wait.UntilAsync(() => Phase(scheduler, run) == RunPhase.Running);
        await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();

        // The one who asked for the work has some time to collect the result.
        scheduler.Cancel(run);
        await Wait.UntilAsync(() => Phase(scheduler, run) >= RunPhase.Completed && scheduler.IsIdle);
        await Assert.That(scheduler.TryHold(isNow: false)).IsFalse();
        time.Advance(TimeSpan.FromMinutes(Processors));
        await Assert.That(scheduler.TryHold(isNow: false)).IsTrue();

        // From now on nothing starts, because the program stops.
        var late = Submit(scheduler, follower, Guid.Empty, 0);
        scheduler.SetLoad(_calm);
        await Assert.That(Phase(scheduler, late)).IsEqualTo(RunPhase.Queued);
        scheduler.CancelAll();
        await Assert.That(Phase(scheduler, late)).IsEqualTo(RunPhase.Failed);
        await Assert.That(scheduler.Find(late)!.Log.Phase).IsEqualTo(RunPhase.Failed);
    }

    /// <summary>A busy host keeps the work of others away for a while, so that its update gets a chance.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClosingHostTakesNoWorkOfOthers()
    {
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits, new ManualTime(), Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetClosing(true);
        scheduler.SetLoad(_calm);
        var run = Submit(scheduler, follower, Guid.Empty, 0);
        await Assert.That(Phase(scheduler, run)).IsEqualTo(RunPhase.Queued);

        scheduler.SetClosing(false);
        scheduler.SetLoad(_calm);
        await Wait.UntilAsync(() => Phase(scheduler, run) == RunPhase.Running);
    }

    /// <summary>A pause acknowledges only after the interrupted attempt has left, and resumes in the same log.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PauseWaitsForExitAndResumeKeepsIdentity()
    {
        const int resumedAttempts = 2;
        var exiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        Func<RunExecution, Task> launch = async run =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            run.Started();
            try
            {
                await Task.Delay(Timeout.Infinite, run.Stopping);
            }
            catch (OperationCanceledException)
            {
                if (attempt == 1)
                {
                    stopped.SetResult();
                    await exiting.Task;
                }
            }
        };

        using var scheduler = new RunScheduler(launch, static _ => { }, _limits, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var id = Submit(scheduler, follower, Guid.Empty, 0);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Running);
        var logId = scheduler.Find(id)!.Log.Id;
        scheduler.SetPaused(id, true);
        await stopped.Task;
        await Assert.That(Phase(scheduler, id)).IsEqualTo(RunPhase.Pausing);
        exiting.SetResult();
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Paused);
        scheduler.SetPaused(id, false);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Running && attempts == resumedAttempts);
        await Assert.That(scheduler.Find(id)!.Log.Id).IsEqualTo(logId);
        scheduler.Cancel(id);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Cancelled);
    }

    /// <summary>Queued work survives suspension and stopping a paused run ends it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PausedQueuedRunResumesOnlyWithCapacity()
    {
        using var scheduler = new RunScheduler(HoldAsync, static _ => { }, _limits with { MaxAgents = 1 }, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var first = Submit(scheduler, follower, Guid.Empty, 0);
        await Wait.UntilAsync(() => Phase(scheduler, first) == RunPhase.Running);
        var second = Submit(scheduler, follower, Guid.Empty, 0);
        scheduler.SetPaused(second, true);
        await Assert.That(Phase(scheduler, second)).IsEqualTo(RunPhase.Paused);
        scheduler.SetPaused(second, false);
        await Assert.That(Phase(scheduler, second)).IsEqualTo(RunPhase.Queued);
        scheduler.SetPaused(second, true);
        scheduler.Cancel(second);
        await Assert.That(Phase(scheduler, second)).IsEqualTo(RunPhase.Cancelled);
        scheduler.Cancel(first);
        await Wait.UntilAsync(() => scheduler.IsIdle);
    }

    /// <summary>An external job retains capacity until it has really stopped.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudPauseWaitsForExternalCompletion()
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<RunExecution, Task> launch = async run =>
        {
            run.IsCloud = true;
            run.Started();
            await finish.Task;
            run.DeferredCompletion = new(RunPhase.Completed);
        };

        using var scheduler = new RunScheduler(launch, static _ => { }, _limits, TimeProvider.System, Processors);
        using var follower = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var id = Submit(scheduler, follower, Guid.Empty, 0);
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Running);
        scheduler.SetPaused(id, true);
        await Assert.That(Phase(scheduler, id)).IsEqualTo(RunPhase.Pausing);
        await Assert.That(scheduler.Find(id)!.Stopping.IsCancellationRequested).IsFalse();
        await Assert.That(scheduler.IsIdle).IsFalse();
        finish.SetResult();
        await Wait.UntilAsync(() => Phase(scheduler, id) == RunPhase.Paused);
        scheduler.SetPaused(id, false);
        await Assert.That(Phase(scheduler, id)).IsEqualTo(RunPhase.Completed);
    }

    /// <summary>Answers from an interrupted attempt cannot change the paused phase.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PausingWithdrawsApprovalWhenStopped()
    {
        using var log = new RunLog(Guid.NewGuid());
        var answer = log.AskAsync(0, new(new("approve", "detail"), []), out var questionId);
        log.SetPhase(0, new(RunPhase.Pausing));
        log.SetPhase(0, new(RunPhase.Paused));
        await Assert.That((await answer).IsAllowed).IsFalse();
        log.Resolve(questionId, RunAnswer.Declined);
        await Assert.That(log.Phase).IsEqualTo(RunPhase.Paused);
    }

    /// <summary>Plays an agent that works until it is stopped.</summary>
    /// <param name="run">The run.</param>
    /// <returns>A task that ends with the agent.</returns>
    private static async Task HoldAsync(RunExecution run)
    {
        run.Started();
        await Task.Delay(Timeout.Infinite, run.Stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        run.Log.SetPhase(0, run.StopReason);
    }

    /// <summary>Submits a run.</summary>
    /// <param name="scheduler">The scheduler.</param>
    /// <param name="follower">The peer.</param>
    /// <param name="task">The task.</param>
    /// <param name="epoch">How often the task has changed hands.</param>
    /// <param name="master">The host at which the user sits, when it is this one.</param>
    /// <returns>The run.</returns>
    private static Guid Submit(RunScheduler scheduler, FrameSender follower, Guid task, int epoch, Guid master = default)
    {
        var id = Guid.NewGuid();
        scheduler.Submit(
            new(id, "a", "b", string.Empty, string.Empty, PermissionLevel.Full, Path.GetTempPath(), string.Empty, "go", string.Empty, task, epoch) { MasterHostId = master },
            follower);
        return id;
    }

    /// <summary>Gets the phase of a run.</summary>
    /// <param name="scheduler">The scheduler.</param>
    /// <param name="id">The run.</param>
    /// <returns>The phase.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RunPhase Phase(RunScheduler scheduler, Guid id) => scheduler.Find(id)!.Log.Phase;
}
