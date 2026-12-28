// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Executes tasks and independent bounded resource cleanup.</summary>
internal sealed partial class MachineCoordinator
{
    /// <summary>Maximum duration of each independent cleanup request.</summary>
    private static readonly TimeSpan _cleanupTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Explains incomplete steps without repeating provider output.</summary>
    /// <param name="lease">Current release state.</param>
    /// <param name="problems">Failed cleanup steps.</param>
    /// <param name="storage">Whether ownership checkpoints were saved.</param>
    /// <returns>The user-facing result.</returns>
    private static string CleanupDetail(MachineLease lease, List<string> problems, bool storage)
    {
        var message = $"{lease.Failure} {string.Join(' ', problems)}".Trim();
        if (lease.Released)
        {
            message += " Resource release was confirmed.";
        }

        return storage ? message : $"{message} Machine history could not be saved. Retry cleanup and preserve the ownership journal.";
    }

    /// <summary>Classifies errors without persisting provider diagnostics or credentials.</summary>
    /// <param name="error">Startup or task error.</param>
    /// <returns>An actionable explanation.</returns>
    private static string ExplainFailure(Exception error)
    {
        if (error is System.Security.Authentication.AuthenticationException)
        {
            return "SSH or node authentication failed. Verify the known host, selected account and pairing before another launch.";
        }

        return error.Message.Contains("approval", StringComparison.OrdinalIgnoreCase) || error.Message.Contains("permission", StringComparison.OrdinalIgnoreCase)
            ? "The task needs an approval or permission that was not granted. Review its access and agent settings."
            : Remote.RemoteLaunch.Explain(error.Message) ?? "Provisioning or task startup failed. Check the provider and selected agent before another launch.";
    }

    /// <summary>Runs the paid operation after returning its durable identifier.</summary>
    /// <param name="lease">Approved ownership record.</param>
    /// <param name="session">Cancellation and expiry state.</param>
    /// <returns>The full machine lifetime.</returns>
    private async Task ExecuteAsync(MachineLease lease, Session session)
    {
        await Task.Yield();
        try
        {
            session.Stop.Token.ThrowIfCancellationRequested();
            var target = await _provider.ProvisionAsync(lease.Quote, lease.Deadline, session.Stop.Token);
            session.Stop.Token.ThrowIfCancellationRequested();
            lease = lease with { Status = Running, Detail = "The task is running on its isolated machine." };
            Commit(lease);
            await _host.RunAsync(lease.Quote, target, session.Stop.Token);
            session.Stop.Token.ThrowIfCancellationRequested();
            lease = lease with { Outcome = Completed };
        }
        catch (OperationCanceledException) when (session.Stop.IsCancellationRequested)
        {
            lease = lease with { Outcome = session.HasExpired ? Expired : Cancelled };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            lease = lease with { Outcome = Failed, Failure = ExplainFailure(error) };
        }
        finally
        {
            await session.ExpiryStop.CancelAsync();
            await session.Expiry;
            await CleanupAsync(lease);
            _ = _sessions.Remove(lease.Id);
            session.Dispose();
        }
    }

    /// <summary>Cancels startup or task execution when the approved lifetime ends.</summary>
    /// <param name="lease">Absolute deadline.</param>
    /// <param name="session">Owned operation.</param>
    /// <returns>The expiry timer.</returns>
    private async Task ExpireAsync(MachineLease lease, Session session)
    {
        var remaining = lease.Deadline - _clock.GetUtcNow();
        try
        {
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, _clock, session.ExpiryStop.Token);
            }

            if (!session.ExpiryStop.IsCancellationRequested)
            {
                session.HasExpired = true;
                await session.Stop.CancelAsync();
            }
        }
        catch (OperationCanceledException) when (session.ExpiryStop.IsCancellationRequested)
        {
            // A terminal task no longer needs the lifetime timer.
        }
    }

    /// <summary>Starts one in-memory operation after its journal entry exists.</summary>
    /// <param name="lease">Durable ownership state.</param>
    /// <param name="token">Caller cancellation.</param>
    private void Start(MachineLease lease, CancellationToken token)
    {
        var session = new Session(CancellationTokenSource.CreateLinkedTokenSource(token, _shutdown.Token));
        _sessions.Add(lease.Id, session);
        session.Expiry = ExpireAsync(lease, session);
        session.Work = ExecuteAsync(lease, session);
    }

    /// <summary>Shares one cleanup attempt among cancellation, restart and shutdown.</summary>
    /// <param name="lease">Owned machine.</param>
    /// <returns>The existing or new cleanup attempt.</returns>
    private Task CleanupAsync(MachineLease lease)
    {
        if (_cleanups.TryGetValue(lease.Id, out var pending))
        {
            return pending;
        }

        var work = RunCleanupAsync(lease);
        _cleanups.Add(lease.Id, work);
        return work;
    }

    /// <summary>Removes the in-memory cleanup guard once its complete attempt settles.</summary>
    /// <param name="lease">Owned machine.</param>
    /// <returns>The full cleanup task.</returns>
    private async Task RunCleanupAsync(MachineLease lease)
    {
        await Task.Yield();
        try
        {
            await CleanupCoreAsync(lease);
        }
        finally
        {
            _ = _cleanups.Remove(lease.Id);
        }
    }

    /// <summary>Recovers owned work and attempts release even when another cleanup step fails.</summary>
    /// <param name="lease">Latest ownership snapshot.</param>
    /// <returns>The cleanup attempt.</returns>
    private async Task CleanupCoreAsync(MachineLease lease)
    {
        var problems = new List<string>();
        var storage = TryCommit(lease with { Status = Recovering, NeedsAttention = false, Detail = "Stopping the task and recovering its workspace." });
        lease = await DetachAsync(lease, problems);
        lease = await RecoverAsync(lease, problems);
        storage &= TryCommit(lease with { Status = Releasing, Detail = "Releasing resources owned by this lease." });
        lease = await ReleaseAsync(lease, problems);
        var needsAttention = problems.Count > 0 || !storage;
        var outcome = lease.Outcome.Length > 0 ? lease.Outcome : Interrupted;
        lease = lease with
        {
            Status = needsAttention ? CleanupNeeded : outcome,
            Outcome = outcome,
            NeedsAttention = needsAttention,
            Detail = needsAttention ? CleanupDetail(lease, problems, storage) : $"{lease.Failure} The owned machine was released. Recovered work is shown below when available.".Trim(),
        };
        _ = TryCommit(lease);
    }

    /// <summary>Stops only task sessions owned by the same lease.</summary>
    /// <param name="lease">Owned machine.</param>
    /// <param name="problems">Actionable cleanup results.</param>
    /// <returns>The updated checkpoint.</returns>
    private async Task<MachineLease> DetachAsync(MachineLease lease, List<string> problems)
    {
        if (lease.Detached)
        {
            return lease;
        }

        try
        {
            using var deadline = new CancellationTokenSource(_cleanupTimeout);
            await _host.DetachAsync(lease.Id, deadline.Token).WaitAsync(deadline.Token);
            return lease with { Detached = true };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            problems.Add("Task disconnection could not be confirmed.");
            return lease;
        }
    }

    /// <summary>Retrieves work under an independent cancellation deadline.</summary>
    /// <param name="lease">The reviewed resource.</param>
    /// <param name="problems">Actionable cleanup results.</param>
    /// <returns>The recovery checkpoint.</returns>
    private async Task<MachineLease> RecoverAsync(MachineLease lease, List<string> problems)
    {
        if (lease.Recovered)
        {
            return lease;
        }

        try
        {
            using var deadline = new CancellationTokenSource(_cleanupTimeout);
            var recovery = await _provider.RecoverAsync(lease.Quote, deadline.Token).WaitAsync(deadline.Token);
            return lease with { Recovered = true, Recovery = recovery ?? string.Empty };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            problems.Add("Workspace recovery failed. Release still proceeds to stop further charges.");
            return lease;
        }
    }

    /// <summary>Attempts release regardless of task or workspace failures.</summary>
    /// <param name="lease">The reviewed resource.</param>
    /// <param name="problems">Actionable cleanup results.</param>
    /// <returns>The release checkpoint.</returns>
    private async Task<MachineLease> ReleaseAsync(MachineLease lease, List<string> problems)
    {
        if (lease.Released)
        {
            return lease;
        }

        try
        {
            using var deadline = new CancellationTokenSource(_cleanupTimeout);
            await _provider.ReleaseAsync(lease.Quote, deadline.Token).WaitAsync(deadline.Token);
            return lease with { Released = true };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            problems.Add("Resource release is unconfirmed. Retry cleanup and check the provider for continuing charges.");
            return lease;
        }
    }

    /// <summary>Writes before exposing the replacement snapshot.</summary>
    /// <param name="lease">One updated lease.</param>
    private void Commit(MachineLease lease)
    {
        var next = Replace(lease);
        _store.Save(next);
        _leases = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps resource cleanup moving when storage itself fails.</summary>
    /// <param name="lease">Checkpoint to save.</param>
    /// <returns>Whether the disk checkpoint was confirmed.</returns>
    private bool TryCommit(MachineLease lease)
    {
        try
        {
            Commit(lease);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _leases = Replace(lease with
            {
                Status = CleanupNeeded,
                NeedsAttention = true,
                Detail = "Machine history could not be saved. Resource cleanup is still attempted. Preserve the ownership journal and retry cleanup.",
            });
            Changed?.Invoke(this, EventArgs.Empty);
            return false;
        }
    }

    /// <summary>Constructs a replacement array without changing existing snapshots.</summary>
    /// <param name="lease">Updated ownership state.</param>
    /// <returns>Complete next snapshot.</returns>
    private MachineLease[] Replace(MachineLease lease)
    {
        var index = Array.FindIndex(_leases, item => item.Id == lease.Id);
        if (index < 0)
        {
            return [.. _leases, lease];
        }

        var next = (MachineLease[])_leases.Clone();
        next[index] = lease;
        return next;
    }

    /// <summary>In-memory lifetime for one already recorded resource.</summary>
    /// <param name="stop">Task cancellation.</param>
    private sealed class Session(CancellationTokenSource stop) : IDisposable
    {
        /// <summary>Gets task cancellation.</summary>
        internal CancellationTokenSource Stop { get; } = stop;

        /// <summary>Gets timer cancellation.</summary>
        internal CancellationTokenSource ExpiryStop { get; } = new();

        /// <summary>Gets or sets whether the approved lifetime elapsed.</summary>
        internal bool HasExpired { get; set; }

        /// <summary>Gets or sets the background task.</summary>
        internal Task Work { get; set; } = Task.CompletedTask;

        /// <summary>Gets or sets the expiry timer.</summary>
        internal Task Expiry { get; set; } = Task.CompletedTask;

        /// <inheritdoc/>
        public void Dispose()
        {
            Stop.Dispose();
            ExpiryStop.Dispose();
        }
    }
}
