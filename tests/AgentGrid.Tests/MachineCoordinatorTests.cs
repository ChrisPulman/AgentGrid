// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Machines;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises cost consent, durable ownership and resource cleanup without paid infrastructure.</summary>
internal sealed class MachineCoordinatorTests
{
    /// <summary>Selected lease duration.</summary>
    private const int Minutes = 10;

    /// <summary>Approved maximum total price.</summary>
    private const decimal Budget = 2;

    /// <summary>Exact cost approval cannot be edited, replayed or used after expiry.</summary>
    /// <returns>The consent checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ExactApproval() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        var host = new Host();
        await using var coordinator = new MachineCoordinator(folder.Path, provider, host, time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        await Assert.That(() => coordinator.LaunchAsync(quote, false, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => coordinator.LaunchAsync(quote with { CostUsd = 0 }, true, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => coordinator.LaunchAsync(quote with { Spec = quote.Spec with { Region = "elsewhere" } }, true, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(provider.Provisions).IsZero();
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Assert.That(() => coordinator.LaunchAsync(quote, true, CancellationToken.None)).Throws<InvalidOperationException>();
        await Wait.UntilAsync(() => coordinator.Leases[0].Status == MachineCoordinator.Completed);
        await Assert.That(provider.Recorded).IsTrue();
        await Assert.That(provider.Provisions).IsEqualTo(1);
        await Assert.That(coordinator.Leases[0].Id).IsEqualTo(id);
        await Assert.That(coordinator.Leases[0].Released).IsTrue();
        var expired = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(Minutes));
        await Assert.That(() => coordinator.LaunchAsync(expired, true, CancellationToken.None)).Throws<InvalidOperationException>();
    });

    /// <summary>Quote validation rejects over-budget or modified provider offers before saving ownership.</summary>
    /// <returns>The invalid quote checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InvalidQuotes() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path) { OverBudget = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        await Assert.That(() => coordinator.QuoteAsync(Spec(), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => coordinator.QuoteAsync(Spec() with { Minutes = 0 }, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(coordinator.Leases).IsEmpty();
        await Assert.That(provider.Provisions).IsZero();
    });

    /// <summary>Every failed startup still attempts recovery and release for its ownership key.</summary>
    /// <returns>The failure cleanup checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailedStartupReleases() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path) { FailProvision = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        _ = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => coordinator.Leases[0].Status == MachineCoordinator.Failed);
        await Assert.That(provider.Recoveries).IsEqualTo(1);
        await Assert.That(provider.Releases).IsEqualTo(1);
        const int priorCall = 2;
        await Assert.That(provider.Calls[^priorCall]).IsEqualTo("recover");
        await Assert.That(provider.Calls[^1]).IsEqualTo("release");
    });

    /// <summary>Cancelling an active task stops it and uses fresh cleanup tokens.</summary>
    /// <returns>The cancellation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancellationRecovers() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        var host = new Host { Hold = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, host, time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => host.Runs > 0);
        await coordinator.CancelAsync(id);
        await Assert.That(coordinator.Leases[0].Status).IsEqualTo(MachineCoordinator.Cancelled);
        await Assert.That(coordinator.Leases[0].Recovery).IsEqualTo(folder.Path);
        await Assert.That(host.Stopped).IsTrue();
        await Assert.That(provider.CleanupWasCancelled).IsFalse();
        await Assert.That(provider.Releases).IsEqualTo(1);
    });

    /// <summary>Cancellation before the queued start cannot issue a provisioning request.</summary>
    /// <returns>The queued cancellation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelBeforeProvision() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await coordinator.CancelAsync(id);
        await Assert.That(provider.Provisions).IsZero();
        await Assert.That(provider.Releases).IsEqualTo(1);
        await Assert.That(coordinator.Leases[0].Status).IsEqualTo(MachineCoordinator.Cancelled);
    });

    /// <summary>Concurrent shutdown and cancellation share cleanup of the same resource.</summary>
    /// <returns>The shutdown checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShutdownSharesCleanup() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        var host = new Host { Hold = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, host, time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => host.Runs > 0);
        var cancellation = coordinator.CancelAsync(id);
        await coordinator.DisposeAsync();
        await cancellation;
        await Assert.That(provider.Provisions).IsEqualTo(1);
        await Assert.That(provider.Recoveries).IsEqualTo(1);
        await Assert.That(provider.Releases).IsEqualTo(1);
        await Assert.That(coordinator.Leases[0].Released).IsTrue();
    });

    /// <summary>Task expiry is enforced even while provisioning has not completed.</summary>
    /// <returns>The timer checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StartupExpires() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new LeaseClock();
        var provider = new Provider(time, folder.Path) { HoldProvision = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        _ = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => provider.Provisions > 0);
        time.Advance(TimeSpan.FromMinutes(Minutes));
        await Wait.UntilAsync(() => coordinator.Leases[0].Status == MachineCoordinator.Expired);
        await Assert.That(provider.Releases).IsEqualTo(1);
        await Assert.That(provider.CleanupWasCancelled).IsFalse();
    });

    /// <summary>A failed recovery never prevents release, and retry does not launch a second machine.</summary>
    /// <returns>The retry checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RecoveryFailureStillReleases() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path) { FailRecovery = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => coordinator.Leases[0].CanRetry);
        await Assert.That(coordinator.Leases[0].Released).IsTrue();
        provider.FailRecovery = false;
        await coordinator.RetryAsync(id);
        await Assert.That(coordinator.Leases[0].Status).IsEqualTo(MachineCoordinator.Completed);
        await Assert.That(provider.Provisions).IsEqualTo(1);
        await Assert.That(provider.Releases).IsEqualTo(1);
    });

    /// <summary>Restoring any recorded phase cleans its exact resource without repeating paid creation.</summary>
    /// <param name="phase">Interrupted journal phase.</param>
    /// <returns>The restart checks.</returns>
    [Test]
    [Arguments(MachineCoordinator.Provisioning)]
    [Arguments(MachineCoordinator.Running)]
    [Arguments(MachineCoordinator.Recovering)]
    [Arguments(MachineCoordinator.Releasing)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RestartCleansOwnedResource(string phase) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        var quote = await provider.QuoteAsync(Spec(), CancellationToken.None);
        var store = new MachineStore(folder.Path);
        _ = store.Load();
        store.Save([new(quote.Id, quote, time.GetUtcNow().AddMinutes(Minutes), phase, string.Empty, string.Empty)]);
        await using (var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time))
        {
            await coordinator.RestoreAsync();
            await Assert.That(coordinator.Leases[0].Status).IsEqualTo(MachineCoordinator.Interrupted);
        }

        await using var restarted = new MachineCoordinator(folder.Path, provider, new Host(), time);
        await restarted.RestoreAsync();
        await Assert.That(provider.Provisions).IsZero();
        await Assert.That(provider.Recoveries).IsEqualTo(1);
        await Assert.That(provider.Releases).IsEqualTo(1);
    });

    /// <summary>A release failure remains actionable and a retry only repeats the unconfirmed step.</summary>
    /// <returns>The failed cleanup checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReleaseCanRetry() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path) { FailRelease = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, new Host(), time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => coordinator.Leases[0].CanRetry);
        await Assert.That(coordinator.Leases[0].Released).IsFalse();
        provider.FailRelease = false;
        await coordinator.RetryAsync(id);
        await Assert.That(coordinator.Leases[0].Released).IsTrue();
        await Assert.That(provider.Provisions).IsEqualTo(1);
        await Assert.That(provider.Recoveries).IsEqualTo(1);
    });

    /// <summary>Journal damage after launch cannot strand a paid resource.</summary>
    /// <returns>The storage failure checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task JournalFailureStillReleases() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var time = new ManualTime();
        var provider = new Provider(time, folder.Path);
        var host = new Host { Hold = true };
        await using var coordinator = new MachineCoordinator(folder.Path, provider, host, time);
        var quote = await coordinator.QuoteAsync(Spec(), CancellationToken.None);
        var id = await coordinator.LaunchAsync(quote, true, CancellationToken.None);
        await Wait.UntilAsync(() => host.Runs > 0);
        await File.WriteAllTextAsync(Path.Combine(folder.Path, MachineStore.FileName), "invalid");
        await coordinator.CancelAsync(id);
        await Assert.That(provider.Releases).IsEqualTo(1);
        await Assert.That(coordinator.Leases[0].CanRetry).IsTrue();
        await Assert.That(coordinator.Leases[0].Detail).Contains("history");
    });

    /// <summary>Creates fixed owner choices.</summary>
    /// <returns>The task configuration.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MachineSpec Spec() => new("provider", "image", "size", "region", Minutes, Budget, "repository", "main", "agent", "Read the project.");

    /// <summary>Deterministic resource adapter with failure injection.</summary>
    /// <param name="clock">Quote clock.</param>
    /// <param name="folder">Durable journal and recovered artifact fixture.</param>
    private sealed class Provider(TimeProvider clock, string folder) : IMachineProvider
    {
        /// <summary>Expected quoted charge.</summary>
        private const decimal Price = 1;

        /// <summary>Gets the observed resource operation order.</summary>
        internal List<string> Calls { get; } = [];

        /// <summary>Gets or sets whether quote exceeds the owner's budget.</summary>
        internal bool OverBudget { get; set; }

        /// <summary>Gets or sets whether startup fails after recording ownership.</summary>
        internal bool FailProvision { get; set; }

        /// <summary>Gets or sets whether startup waits for cancellation.</summary>
        internal bool HoldProvision { get; set; }

        /// <summary>Gets or sets whether recovery fails.</summary>
        internal bool FailRecovery { get; set; }

        /// <summary>Gets or sets whether release fails.</summary>
        internal bool FailRelease { get; set; }

        /// <summary>Gets paid startup calls.</summary>
        internal int Provisions { get; private set; }

        /// <summary>Gets workspace recovery calls.</summary>
        internal int Recoveries { get; private set; }

        /// <summary>Gets resource release calls.</summary>
        internal int Releases { get; private set; }

        /// <summary>Gets whether ownership existed at the first paid call.</summary>
        internal bool Recorded { get; private set; }

        /// <summary>Gets whether an already cancelled token reached cleanup.</summary>
        internal bool CleanupWasCancelled { get; private set; }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<MachineQuote> QuoteAsync(MachineSpec spec, CancellationToken token) =>
            Task.FromResult(new MachineQuote(Guid.NewGuid(), spec, OverBudget ? spec.BudgetUsd + Price : Price, clock.GetUtcNow().AddMinutes(1), "test quote"));

        /// <inheritdoc/>
        public async Task<MachineTarget> ProvisionAsync(MachineQuote quote, DateTimeOffset deadline, CancellationToken token)
        {
            Provisions++;
            Calls.Add("provision");
            Recorded = Array.Exists(new MachineStore(folder).Load(), lease => lease.Id == quote.Id);
            if (HoldProvision)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }

            return FailProvision ? throw new IOException("Startup failed.") : new("alias", "/checkout");
        }

        /// <inheritdoc/>
        public Task<string> RecoverAsync(MachineQuote quote, CancellationToken token)
        {
            Recoveries++;
            Calls.Add("recover");
            CleanupWasCancelled |= token.IsCancellationRequested;
            return FailRecovery ? Task.FromException<string>(new IOException("Recovery failed.")) : Task.FromResult(folder);
        }

        /// <inheritdoc/>
        public Task ReleaseAsync(MachineQuote quote, CancellationToken token)
        {
            Releases++;
            Calls.Add("release");
            CleanupWasCancelled |= token.IsCancellationRequested;
            return FailRelease ? Task.FromException(new IOException("Release failed.")) : Task.CompletedTask;
        }
    }

    /// <summary>Task adapter that can wait for a cancellation.</summary>
    private sealed class Host : IMachineHost
    {
        /// <summary>Gets or sets whether a task remains active.</summary>
        internal bool Hold { get; set; }

        /// <summary>Gets task starts.</summary>
        internal int Runs { get; private set; }

        /// <summary>Gets whether cancellation stopped the task.</summary>
        internal bool Stopped { get; private set; }

        /// <inheritdoc/>
        public async Task RunAsync(MachineQuote quote, MachineTarget target, CancellationToken token)
        {
            Runs++;
            try
            {
                if (Hold)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
            }
            finally
            {
                Stopped = true;
            }
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task DetachAsync(Guid id, CancellationToken token) => Task.CompletedTask;
    }

    /// <summary>One-shot timer clock used by Task.Delay for expiry checks.</summary>
    private sealed class LeaseClock : TimeProvider
    {
        /// <summary>Registered timers.</summary>
        private readonly List<LeaseTimer> _timers = [];

        /// <summary>Current UTC time.</summary>
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override DateTimeOffset GetUtcNow() => _now;

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new LeaseTimer(this, callback, state, dueTime);
            _timers.Add(timer);
            return timer;
        }

        /// <summary>Moves the clock and fires due one-shot timers.</summary>
        /// <param name="elapsed">Elapsed lifetime.</param>
        internal void Advance(TimeSpan elapsed)
        {
            _now += elapsed;
            foreach (var timer in _timers.ToArray())
            {
                timer.Fire();
            }
        }

        /// <summary>Tracks one Task.Delay deadline.</summary>
        /// <param name="clock">Owning manual clock.</param>
        /// <param name="callback">Delay completion.</param>
        /// <param name="state">Delay state.</param>
        /// <param name="due">Remaining lifetime.</param>
        private sealed class LeaseTimer(LeaseClock clock, TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            /// <summary>Next firing time.</summary>
            private DateTimeOffset _due = clock.GetUtcNow() + due;

            /// <summary>Whether the timer was disposed or already fired.</summary>
            private bool _stopped;

            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Dispose() => _stopped = true;

            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }

            /// <inheritdoc/>
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = clock.GetUtcNow() + dueTime;
                return !_stopped;
            }

            /// <summary>Completes the delay once its approved lifetime has elapsed.</summary>
            internal void Fire()
            {
                if (_stopped || clock.GetUtcNow() < _due)
                {
                    return;
                }

                _stopped = true;
                callback(state);
            }
        }
    }
}
