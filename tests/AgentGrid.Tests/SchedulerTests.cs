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
        await Wait.UntilAsync(() => Phase(scheduler, second) == RunPhase.Running);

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
