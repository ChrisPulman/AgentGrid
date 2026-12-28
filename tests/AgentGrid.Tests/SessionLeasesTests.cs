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

/// <summary>Checks that structured turns and interactive processes cannot share a native session.</summary>
internal sealed class SessionLeasesTests
{
    /// <summary>The conversation identity shared across installation aliases.</summary>
    private const string Session = "native-session";

    /// <summary>The second conversation that a driver reports.</summary>
    private const string NextSession = "next-session";

    /// <summary>The fake host processor count.</summary>
    private const int Processors = 4;

    /// <summary>Allows concurrent independent work.</summary>
    private static readonly NodeLimits _limits = new(4, 100, 0, 1, PermissionLevel.Full);

    /// <summary>A host with ample capacity.</summary>
    private static readonly HostLoad _calm = new(0, long.MaxValue, long.MaxValue / 2);

    /// <summary>Installation aliases cannot bypass a lease using another UUID spelling.</summary>
    /// <returns>The canonical identity checks.</returns>
    [Test]
    internal async Task CanonicalizesProviderUuids()
    {
        var leases = new SessionLeases();
        var id = Guid.NewGuid();
        using var lease = leases.TryAcquire(id.ToString("D"))!;
        await Assert.That(leases.TryAcquire(id.ToString("N").ToUpperInvariant())).IsNull();
        await Assert.That(leases.TryBind(lease, id.ToString("B"))).IsTrue();
    }

    /// <summary>Every reported identity remains protected until the process has ended.</summary>
    /// <returns>The ownership assertions.</returns>
    [Test]
    internal async Task HoldsEveryIdentityUntilDisposal()
    {
        var leases = new SessionLeases();
        var first = leases.TryAcquire(Session)!;
        using var fresh = leases.TryAcquire(string.Empty)!;
        await Assert.That(leases.TryAcquire(Session)).IsNull();
        await Assert.That(leases.TryBind(first, Session)).IsTrue();
        await Assert.That(leases.TryBind(first, NextSession)).IsTrue();
        await Assert.That(leases.TryBind(fresh, Session)).IsFalse();
        await Assert.That(leases.TryAcquire(NextSession)).IsNull();
        first.Dispose();
        using var resumed = leases.TryAcquire(Session);
        await Assert.That(resumed).IsNotNull();
        first.Dispose();
        await Assert.That(leases.TryAcquire(Session)).IsNull();
        await Assert.That(leases.TryBind(first, "late-session")).IsFalse();
        using var next = leases.TryAcquire(NextSession);
        await Assert.That(next).IsNotNull();
    }

    /// <summary>A reservation cannot be moved between node registries.</summary>
    /// <returns>The admission assertions.</returns>
    [Test]
    internal async Task RejectsForeignAndEmptyBindings()
    {
        var first = new SessionLeases();
        var second = new SessionLeases();
        using var lease = first.TryAcquire(string.Empty)!;
        using var another = first.TryAcquire(string.Empty);
        await Assert.That(another).IsNotNull();
        await Assert.That(second.TryBind(lease, Session)).IsFalse();
        await Assert.That(first.TryBind(lease, string.Empty)).IsFalse();
        await Assert.That(first.TryBind(lease, Session)).IsTrue();
    }

    /// <summary>The scheduler refuses an already owned conversation before launching a provider.</summary>
    /// <returns>The conflicting admission checks.</returns>
    [Test]
    internal async Task RefusesTerminalOwnedSession()
    {
        var launches = 0;
        using var scheduler = new RunScheduler(
            run =>
            {
                _ = Interlocked.Increment(ref launches);
                return Task.CompletedTask;
            },
            static _ => { },
            _limits,
            TimeProvider.System,
            Processors);
        using var lease = scheduler.Leases.TryAcquire(Session)!;
        using var sender = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var request = Request(Session);
        scheduler.Submit(request, sender);
        await Assert.That(scheduler.Find(request.RunId)!.Log.Phase).IsEqualTo(RunPhase.Failed);
        await Assert.That(scheduler.Find(request.RunId)!.StopReason.Failure).IsEqualTo(RunFailure.Refused);
        await Assert.That(launches).IsZero();
    }

    /// <summary>Cancellation releases the conversation only after its provider process exits.</summary>
    /// <returns>The scheduler lifecycle checks.</returns>
    [Test]
    internal async Task ReleasesAfterTheDriverExits()
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = new RunScheduler(
            async run =>
            {
                run.Session(Session);
                run.Started();
                await released.Task;
            },
            static _ => { },
            _limits,
            TimeProvider.System,
            Processors);
        using var sender = new FrameSender(Stream.Null);
        scheduler.SetLoad(_calm);
        var request = Request(string.Empty);
        scheduler.Submit(request, sender);
        await Wait.UntilAsync(() => scheduler.Find(request.RunId)!.Log.Phase == RunPhase.Running);
        await Assert.That(scheduler.Leases.TryAcquire(Session)).IsNull();
        scheduler.Cancel(request.RunId);
        await Assert.That(scheduler.Leases.TryAcquire(Session)).IsNull();
        released.SetResult();
        await Wait.UntilAsync(() => scheduler.IsIdle);
        using var resumed = scheduler.Leases.TryAcquire(Session);
        await Assert.That(resumed).IsNotNull();
    }

    /// <summary>Two new processes cannot adopt the same provider conversation.</summary>
    /// <returns>The late identity refusal checks.</returns>
    [Test]
    internal async Task RefusesReportedConversationCollision()
    {
        var leases = new SessionLeases();
        using var lease = leases.TryAcquire(Session)!;
        using var fresh = leases.TryAcquire(string.Empty)!;
        using var execution = new RunExecution(Request(string.Empty), TimeProvider.System) { SessionClaim = id => leases.TryBind(fresh, id) };
        await Assert.That(() => execution.Session(Session)).Throws<InvalidOperationException>();
        await Assert.That(execution.StopReason.Failure).IsEqualTo(RunFailure.Refused);
        await Assert.That(execution.IsStopped).IsTrue();
    }

    /// <summary>Builds a task with its own identities and one native conversation.</summary>
    /// <param name="session">The native provider session.</param>
    /// <returns>The request.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RunRequest Request(string session) =>
        new(Guid.NewGuid(), "agent", "Agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, Path.GetTempPath(), string.Empty, "Review", session, Guid.NewGuid(), 0);
}
