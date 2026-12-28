// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Machines;
using AgentGrid.App.Services.Remote;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Runs each quoted task through a private, short-lived node connection.</summary>
internal sealed partial class MainViewModel : IMachineHost
{
    /// <summary>Temporary hosts never enter the saved grid or its credential exchange.</summary>
    private readonly Dictionary<Guid, HostViewModel> _machinesByHost = [];

    /// <summary>Current host for each lease.</summary>
    private readonly Dictionary<Guid, Guid> _machineHosts = [];

    /// <summary>Loads the lease journal only on first use or when recovering an earlier run.</summary>
    private MachineCoordinator? _machines;

    /// <summary>Gets the disposable machine controller.</summary>
    internal MachineCoordinator Machines => _machines ??= new(_store.Folder, new MachineProvider(), this, TimeProvider.System);

    /// <inheritdoc/>
    async Task IMachineHost.RunAsync(MachineQuote quote, MachineTarget target, CancellationToken token)
    {
        SavedHost? paired = null;
        using var connection = new RemoteManager(host => paired = host, id => FindHost(id)?.Saved);
        await connection.ConnectAsync(false, target.Alias, string.Empty, token);
        try
        {
            if (paired is null || paired.Id != paired.RemoteProfile)
            {
                throw new IOException("The service did not return the new isolated profile.");
            }

            await RunMachineAsync(quote, target, paired, token);
        }
        finally
        {
            if (paired is not null)
            {
                await connection.StopAsync(paired.Id);
            }
        }
    }

    /// <inheritdoc/>
    async Task IMachineHost.DetachAsync(Guid id, CancellationToken token)
    {
        if (_machineHosts.Remove(id, out var hostId) && _machinesByHost.Remove(hostId, out var host))
        {
            await host.DisposeAsync();
        }

        EndMachineThread(id);
    }

    /// <summary>Attaches an already authenticated temporary host and waits for the requested agent.</summary>
    /// <param name="quote">Reviewed lease.</param>
    /// <param name="target">Private checkout.</param>
    /// <param name="paired">Single-use service identity.</param>
    /// <param name="token">Lease lifetime.</param>
    /// <returns>The entire requested task.</returns>
    /// <exception cref="InvalidOperationException">The task or host is already known.</exception>
    internal async Task RunMachineAsync(MachineQuote quote, MachineTarget target, SavedHost paired, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_threads.ContainsKey(quote.Id) || FindHost(paired.Id) is not null || _machineHosts.ContainsKey(quote.Id))
        {
            throw new InvalidOperationException("The machine or task is already in use.");
        }

        var host = CreateHost(paired, isLocal: false);
        _machinesByHost.Add(paired.Id, host);
        _machineHosts.Add(quote.Id, paired.Id);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMinutes(1));
            var agent = await WaitForAgentAsync(host, quote.Spec.Agent, deadline.Token);
            await VerifyMachineAsync(host, target, quote.Spec, deadline.Token);
            await FollowMachineAsync(host, agent, target, quote, token);
        }
        finally
        {
            await ((IMachineHost)this).DetachAsync(quote.Id, CancellationToken.None);
        }
    }

    /// <summary>Waits for the exact non-hosted installation without falling back to another account.</summary>
    /// <param name="host">Temporary computer.</param>
    /// <param name="name">Installation ID or unique name.</param>
    /// <param name="token">Startup deadline.</param>
    /// <returns>The selected provider.</returns>
    /// <exception cref="InvalidOperationException">The selection is ambiguous or hosted elsewhere.</exception>
    private static async Task<NodeViewModel> WaitForAgentAsync(HostViewModel host, string name, CancellationToken token)
    {
        const int interval = 250;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var match = SelectAgent(host, name);
            if (host.IsOnline && match is { IsReady: true })
            {
                return match.Agent.IsHosted ? throw new InvalidOperationException("Select an agent installed on the machine.") : match;
            }

            _ = await timer.WaitForNextTickAsync(token);
        }
    }

    /// <summary>Resolves an unambiguous installation.</summary>
    /// <param name="host">Private host.</param>
    /// <param name="name">Agent identifier or name.</param>
    /// <returns>The single match when available.</returns>
    /// <exception cref="InvalidOperationException">The provider name is ambiguous.</exception>
    private static NodeViewModel? SelectAgent(HostViewModel host, string name)
    {
        NodeViewModel? match = null;
        foreach (var node in host.Nodes)
        {
            if (node.InstallationId == name)
            {
                return node;
            }

            if (!string.Equals(node.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (match is not null)
            {
                throw new InvalidOperationException("Use a unique installation ID for this machine.");
            }

            match = node;
        }

        return match;
    }

    /// <summary>Checks the remote repository via the paired connection before sending the task.</summary>
    /// <param name="host">Temporary computer.</param>
    /// <param name="target">Native workspace.</param>
    /// <param name="spec">Reviewed source.</param>
    /// <param name="token">Startup deadline.</param>
    /// <returns>The repository validation.</returns>
    /// <exception cref="IOException">The checked-out source differs from the approved source.</exception>
    private static async Task VerifyMachineAsync(HostViewModel host, MachineTarget target, MachineSpec spec, CancellationToken token)
    {
        var answer = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.Read, target.Checkout), token);
        if (answer.Problem.Length != 0 || answer.State is not { Files.Length: 0, Merging.Length: 0 } state
            || state.Root != target.Checkout || state.Remote != spec.Repository || state.HeadCommit.Length == 0
            || (state.Branch != spec.Revision && !string.Equals(state.HeadCommit, spec.Revision, StringComparison.OrdinalIgnoreCase)))
        {
            throw new IOException("The machine must have a clean checkout of the exact approved repository and revision.");
        }
    }

    /// <summary>Limits a leased node to the task it was assigned.</summary>
    /// <param name="id">Identity of the reporting host.</param>
    /// <param name="runs">Reported work.</param>
    /// <returns>The tasks allowed on this connection.</returns>
    private RunSummary[] FilterMachineRuns(Guid id, RunSummary[] runs) =>
        _machinesByHost.ContainsKey(id)
            ? Array.FindAll(runs, run => _machineHosts.GetValueOrDefault(run.RunId) == id && run.PreviousId == Guid.Empty)
            : runs;

    /// <summary>Recovers leases from an interrupted session without starting a second instance.</summary>
    /// <returns>Reconciliation of unfinished leases.</returns>
    private async Task RestoreMachinesAsync()
    {
        if (!File.Exists(Path.Combine(_store.Folder, MachineStore.FileName)))
        {
            return;
        }

        try
        {
            await Machines.RestoreAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Error = $"Check outstanding task machines. {error.Message}";
        }
    }

    /// <summary>Stops paid work before closing the Master.</summary>
    /// <returns>Recovery and shutdown.</returns>
    private async ValueTask StopMachinesAsync()
    {
        if (_machines is not null)
        {
            await _machines.DisposeAsync();
        }
    }

    /// <summary>Runs a single supervised task without sharing other node credentials.</summary>
    /// <param name="host">Temporary computer.</param>
    /// <param name="agent">Selected installation.</param>
    /// <param name="target">Private checkout.</param>
    /// <param name="quote">Reviewed task.</param>
    /// <param name="token">Lifetime.</param>
    /// <returns>The terminal task status.</returns>
    /// <exception cref="InvalidOperationException">The node refused or failed the task.</exception>
    private async Task FollowMachineAsync(HostViewModel host, NodeViewModel agent, MachineTarget target, MachineQuote quote, CancellationToken token)
    {
        const int interval = 250;
        var id = quote.Id;
        var hostId = host.Saved.Id;
        var permission = agent.MaxPermission < PermissionLevel.Supervised ? agent.MaxPermission : PermissionLevel.Supervised;
        var leader = agent.ToProfile() with { WorkingDirectory = target.Checkout, Permission = permission };
        var project = new ProjectInfo(id, quote.Spec.Image, quote.Spec.Repository, [new(hostId, target.Checkout)]);
        var request = new TaskRequest(id, quote.Spec.Prompt, [leader], [], string.Empty, string.Empty) { Project = project };
        token.ThrowIfCancellationRequested();
        if (!host.Link.StartTask(request))
        {
            throw new InvalidOperationException("The task machine disconnected before launch.");
        }

        try
        {
            var summary = new RunSummary(id, true, Guid.Empty, 0, RunPhase.Queued, request.Prompt) { Project = project, Leader = agent.FullName };
            var thread = Follow(summary, hostId, null);
            thread.Leader = leader;
            SaveConversations();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
            while (thread.IsActive && _threads.ContainsKey(id))
            {
                _ = await timer.WaitForNextTickAsync(token);
            }

            if (thread.Main.Phase != RunPhase.Completed)
            {
                throw new InvalidOperationException("The agent did not complete the task. Review the conversation and recovered work.");
            }
        }
        catch
        {
            host.Link.CancelRun(id);
            throw;
        }
    }

    /// <summary>Prevents expired task cards from remaining active after recovery.</summary>
    /// <param name="id">Lease and turn identifier.</param>
    private void EndMachineThread(Guid id)
    {
        if (!_threads.TryGetValue(id, out var thread) || !thread.IsActive || thread.TaskId != id)
        {
            return;
        }

        var change = new PhaseChange(RunPhase.Cancelled, RunFailure.None, "The task machine session ended.");
        var item = new FeedEvent(thread.HostId, FeedKind.Phase, new(id, 0), 0, null, change);
        thread.Apply(item);
        Inbox.Track(thread, item);
        thread.Refresh();
        SaveConversations();
    }
}
