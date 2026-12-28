// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services.Machines;

/// <summary>Owns paid machine lifetimes and cleanup on the Master dispatcher.</summary>
internal sealed partial class MachineCoordinator : IAsyncDisposable
{
    /// <summary>Provisioning phase.</summary>
    internal const string Provisioning = "Provisioning";

    /// <summary>Task execution phase.</summary>
    internal const string Running = "Running";

    /// <summary>Workspace recovery phase.</summary>
    internal const string Recovering = "Recovering";

    /// <summary>Resource release phase.</summary>
    internal const string Releasing = "Releasing";

    /// <summary>Cleanup requiring an explicit retry.</summary>
    internal const string CleanupNeeded = "Cleanup needed";

    /// <summary>Successful task outcome.</summary>
    internal const string Completed = "Completed";

    /// <summary>User cancellation outcome.</summary>
    internal const string Cancelled = "Cancelled";

    /// <summary>Lease expiry outcome.</summary>
    internal const string Expired = "Expired";

    /// <summary>Task or provisioning failure outcome.</summary>
    internal const string Failed = "Failed";

    /// <summary>Prior process stopped before final cleanup.</summary>
    internal const string Interrupted = "Interrupted";

    /// <summary>Maximum lease time accepted by the Master.</summary>
    private const int MaximumMinutes = 24 * 60;

    /// <summary>Owned resource journal.</summary>
    private readonly MachineStore _store;

    /// <summary>Paid provisioning operations.</summary>
    private readonly IMachineProvider _provider;

    /// <summary>Task attachment.</summary>
    private readonly IMachineHost _host;

    /// <summary>Approval and lifetime clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Stops all active tasks during shutdown.</summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>Unconsumed offers issued by this coordinator.</summary>
    private readonly Dictionary<Guid, MachineQuote> _quotes = [];

    /// <summary>Operations that must settle before their resources can be released.</summary>
    private readonly Dictionary<Guid, Session> _sessions = [];

    /// <summary>Cleanup attempts keyed by owned resource.</summary>
    private readonly Dictionary<Guid, Task> _cleanups = [];

    /// <summary>Last in-memory ownership state.</summary>
    private MachineLease[] _leases;

    /// <summary>Whether startup reconciliation has begun.</summary>
    private int _restored;

    /// <summary>Whether shutdown has begun.</summary>
    private int _closing;

    /// <summary>Initializes a new instance of the <see cref="MachineCoordinator"/> class.</summary>
    /// <param name="folder">Private Master folder.</param>
    /// <param name="provider">Idempotent resource adapter.</param>
    /// <param name="host">Task execution adapter.</param>
    /// <param name="clock">Lease clock.</param>
    internal MachineCoordinator(string folder, IMachineProvider provider, IMachineHost host, TimeProvider clock)
    {
        (_provider, _host, _clock) = (provider, host, clock);
        _store = new(folder);
        _leases = _store.Load();
    }

    /// <summary>Reports a durable or actionable lifecycle transition.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets immutable snapshots of the owned machines.</summary>
    public IReadOnlyList<MachineLease> Leases => _leases;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return;
        }

        _quotes.Clear();
        await _shutdown.CancelAsync();
        var pending = new List<Task>();
        foreach (var session in _sessions.Values)
        {
            pending.Add(session.Work);
        }

        await Task.WhenAll(pending);
        foreach (var lease in _leases)
        {
            if (!lease.Released || !lease.Recovered || !lease.Detached)
            {
                await CleanupAsync(lease with { Outcome = lease.Outcome.Length > 0 ? lease.Outcome : Cancelled });
            }
        }

        _shutdown.Dispose();
    }

    /// <summary>Checks the persistent shape of a cost approval.</summary>
    /// <param name="quote">Offer to validate.</param>
    /// <returns>Whether all approved choices are usable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool ValidQuote(MachineQuote? quote) => quote is not null && quote.Id != Guid.Empty && ValidSpec(quote.Spec)
        && quote.CostUsd >= 0 && quote.CostUsd <= quote.Spec.BudgetUsd && quote.ValidUntil != default && quote.Summary is not null;

    /// <summary>Gets a quote without creating any resource.</summary>
    /// <param name="spec">Owner choices.</param>
    /// <param name="token">Request cancellation.</param>
    /// <returns>The exact reviewable offer.</returns>
    /// <exception cref="InvalidOperationException">The configuration or provider quote is invalid.</exception>
    internal async Task<MachineQuote> QuoteAsync(MachineSpec spec, CancellationToken token)
    {
        RequireOpen();
        if (!ValidSpec(spec))
        {
            throw new InvalidOperationException("Select a provider, image, size, region, task, positive budget and a lifetime up to 24 hours.");
        }

        var quote = await _provider.QuoteAsync(spec, token);
        token.ThrowIfCancellationRequested();
        RequireOpen();
        if (!ValidQuote(quote) || quote.Spec != spec || quote.ValidUntil <= _clock.GetUtcNow() || _quotes.ContainsKey(quote.Id) || Find(quote.Id) is not null)
        {
            throw new InvalidOperationException("The provider returned an expired, duplicate or changed offer. Request a fresh quote.");
        }

        _quotes.Add(quote.Id, quote);
        return quote;
    }

    /// <summary>Durably schedules the approved resource before starting any paid operation.</summary>
    /// <param name="quote">Exact offer shown to the owner.</param>
    /// <param name="approved">Explicit permission to provision at this cost.</param>
    /// <param name="token">Startup and task cancellation.</param>
    /// <returns>The durable lease identifier.</returns>
    /// <exception cref="InvalidOperationException">Approval is absent or the offer changed or expired.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<Guid> LaunchAsync(MachineQuote quote, bool approved, CancellationToken token)
    {
        RequireOpen();
        token.ThrowIfCancellationRequested();
        if (!approved || !_quotes.TryGetValue(quote.Id, out var issued) || issued != quote || !ValidQuote(quote)
            || quote.ValidUntil <= _clock.GetUtcNow() || Find(quote.Id) is not null)
        {
            throw new InvalidOperationException("Review and approve the current quote before provisioning. Changed or expired offers require another quote.");
        }

        var deadline = _clock.GetUtcNow().AddMinutes(quote.Spec.Minutes);
        var lease = new MachineLease(quote.Id, quote, deadline, Provisioning, "The approved machine is being provisioned.", string.Empty);
        Commit(lease);
        _ = _quotes.Remove(quote.Id);
        Start(lease, token);
        return Task.FromResult(lease.Id);
    }

    /// <summary>Cancels the task, retrieves its workspace and releases its machine.</summary>
    /// <param name="id">Owned lease.</param>
    /// <returns>Completion of the cleanup attempt.</returns>
    internal async Task CancelAsync(Guid id)
    {
        if (_sessions.TryGetValue(id, out var session))
        {
            await session.Stop.CancelAsync();
            await session.Work;
            return;
        }

        if (Find(id) is { CanCancel: true } lease)
        {
            await CleanupAsync(lease with { Outcome = Cancelled });
        }
    }

    /// <summary>Retries only cleanup of the same owned resource.</summary>
    /// <param name="id">Lease with an incomplete recovery or release.</param>
    /// <returns>The new cleanup result.</returns>
    /// <exception cref="InvalidOperationException">The lease is unavailable or still running.</exception>
    internal async Task RetryAsync(Guid id)
    {
        RequireOpen();
        if (_sessions.TryGetValue(id, out var session))
        {
            if (Find(id) is not { CanRetry: true })
            {
                throw new InvalidOperationException("Wait for the active task to finish or cancel it before retrying cleanup.");
            }

            await session.Work;
        }

        if (_cleanups.TryGetValue(id, out var cleanup))
        {
            await cleanup;
            return;
        }

        RequireOpen();
        if (Find(id) is not { CanRetry: true } lease)
        {
            throw new InvalidOperationException("Select a machine whose cleanup needs another attempt.");
        }

        await CleanupAsync(lease);
    }

    /// <summary>Reconciles recorded resources after a process interruption without repeating launch.</summary>
    /// <returns>Completion of recovery and release attempts.</returns>
    internal async Task RestoreAsync()
    {
        if (Volatile.Read(ref _closing) != 0 || Interlocked.Exchange(ref _restored, 1) != 0)
        {
            return;
        }

        foreach (var lease in _leases)
        {
            if (!_sessions.ContainsKey(lease.Id) && (!lease.Released || !lease.Recovered || !lease.Detached))
            {
                await CleanupAsync(lease with { Outcome = lease.Outcome.Length > 0 ? lease.Outcome : Interrupted });
            }
        }
    }

    /// <summary>Checks owner-selected limits before any provider call.</summary>
    /// <param name="spec">The requested machine and task.</param>
    /// <returns>Whether choices are complete and bounded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidSpec(MachineSpec? spec) => spec is not null && spec.Minutes is > 0 and <= MaximumMinutes && spec.BudgetUsd > 0
        && ValidSelections(spec) && Present(spec.Repository) && Present(spec.Revision) && Present(spec.Agent) && Present(spec.Prompt);

    /// <summary>Checks the provisioning dimensions.</summary>
    /// <param name="spec">Owner-selected hardware and image.</param>
    /// <returns>Whether every machine selection is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidSelections(MachineSpec spec) => Present(spec.Provider) && Present(spec.Image) && Present(spec.Size) && Present(spec.Region);

    /// <summary>Checks one required choice.</summary>
    /// <param name="value">Choice text.</param>
    /// <returns>Whether the choice is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);

    /// <summary>Refuses new work during shutdown.</summary>
    /// <exception cref="InvalidOperationException">The Master is closing.</exception>
    private void RequireOpen()
    {
        if (Volatile.Read(ref _closing) != 0)
        {
            throw new InvalidOperationException("The Master is closing. No new machines can be launched.");
        }
    }

    /// <summary>Finds the latest immutable lease snapshot.</summary>
    /// <param name="id">Ownership key.</param>
    /// <returns>The matching record.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private MachineLease? Find(Guid id) => Array.Find(_leases, item => item.Id == id);
}
