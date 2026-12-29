// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Keeps links to the hosts of the grid while there is a task to work on.</summary>
/// <param name="self">This host.</param>
/// <param name="selfEndpoint">Gets how to reach this host's own server.</param>
/// <param name="grid">The other hosts.</param>
/// <param name="onRuns">Handles a host's list of tasks, and whether it is the first of a connection.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class PeerHosts(
    NodeIdentity self,
    Func<NodeEndpoint> selfEndpoint,
    GridDirectory grid,
    Action<PeerHost, RunSummary[], bool> onRuns,
    TimeProvider timeProvider) : IAsyncDisposable
{
    /// <summary>How long to wait for the first answer of each host.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    /// <summary>How often to look whether hosts have answered.</summary>
    private static readonly TimeSpan SettleInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>The open links.</summary>
    private readonly ConcurrentDictionary<Guid, PeerHost> _hosts = [];

    /// <summary>Allows one change of the links at a time.</summary>
    private readonly SemaphoreSlim _changing = new(1, 1);

    /// <summary>Gets the current scheduling instant for the live node roster.</summary>
    internal DateTimeOffset UtcNow => timeProvider.GetUtcNow();

    /// <summary>Gets the shared worker assignments for every active task.</summary>
    internal WorkerPool Workers { get; } = new();

    /// <summary>Gets this host's durable identifier.</summary>
    internal Guid SelfId => self.Id;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _ = await CloseAsync(static () => true).ConfigureAwait(false);
        _changing.Dispose();
    }

    /// <summary>Finds a host.</summary>
    /// <param name="hostId">The host.</param>
    /// <returns>The host, or <see langword="null"/> when it is not part of the grid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal PeerHost? Find(Guid hostId) => _hosts.GetValueOrDefault(hostId);

    /// <summary>Returns only the platform reported by the selected host.</summary>
    /// <param name="node">The selected node.</param>
    /// <returns>The platform or empty when unknown.</returns>
    internal string PlatformFor(NodeProfile node)
    {
        if (node.HostId == self.Id)
        {
            return self.Platform.Length > 0 ? self.Platform : ExecutionPlatform.Current;
        }

        return Find(node.HostId)?.Calls.Platform ?? string.Empty;
    }

    /// <summary>Opens links to all hosts of the grid and closes links to hosts that left it.</summary>
    /// <returns>A task that ends when the links are being opened.</returns>
    internal async Task OpenAsync()
    {
        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            var members = grid.ListMembers();
            foreach (var (id, host) in _hosts)
            {
                // A host keeps its link and its work when only its addresses change.
                if (id != self.Id && !(Array.Find(members, member => member.HostId == id) is { } member && host.TryMove(member)) && _hosts.TryRemove(id, out _))
                {
                    await host.DisposeAsync().ConfigureAwait(false);
                }
            }

            var endpoint = selfEndpoint();
            Open(new(self.Id, self.Name, endpoint.Hosts, endpoint.Port, endpoint.Fingerprint, endpoint.Token, string.Empty));
            foreach (var member in members)
            {
                Open(member);
            }
        }
        finally
        {
            _ = _changing.Release();
        }
    }

    /// <summary>Waits until each host has answered or cannot be reached.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends when all hosts have answered or time is up.</returns>
    internal async Task SettleAsync(CancellationToken cancellationToken)
    {
        await OpenAsync().ConfigureAwait(false);
        var startedAt = timeProvider.GetTimestamp();
        using var timer = new PeriodicTimer(SettleInterval);
        while (!HasSettled() && timeProvider.GetElapsedTime(startedAt) < SettleTime)
        {
            _ = await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Closes all links when nobody needs them.</summary>
    /// <param name="isIdle">Checks whether nobody needs them, at a moment when no link is being opened.</param>
    /// <returns>Whether the links are closed.</returns>
    internal async Task<bool> CloseAsync(Func<bool> isIdle)
    {
        await _changing.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!isIdle())
            {
                return false;
            }

            foreach (var (id, _) in _hosts)
            {
                if (_hosts.TryRemove(id, out var host))
                {
                    await host.DisposeAsync().ConfigureAwait(false);
                }
            }

            return true;
        }
        finally
        {
            _ = _changing.Release();
        }
    }

    /// <summary>Opens a link unless there is one.</summary>
    /// <param name="member">The host.</param>
    private void Open(GridMember member)
    {
        if (_hosts.ContainsKey(member.HostId))
        {
            return;
        }

        _ = _hosts.TryAdd(member.HostId, new(member, onRuns, timeProvider, grid.Search));
    }

    /// <summary>Checks whether each host has answered or cannot be reached.</summary>
    /// <returns>Whether they have.</returns>
    private bool HasSettled()
    {
        foreach (var (_, host) in _hosts)
        {
            if (!host.HasSettled || (host.IsOnline && (host.View.Agents.Length == 0 || Array.Exists(host.View.Agents, static agent => agent.Problem == AgentInstallation.Checking))))
            {
                return false;
            }
        }

        return true;
    }
}
