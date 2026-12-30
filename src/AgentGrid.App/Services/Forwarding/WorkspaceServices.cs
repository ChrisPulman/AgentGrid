// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Previews;
using Avalonia.Threading;

namespace AgentGrid.App.Services.Forwarding;

/// <summary>Owns explicitly approved loopback forwards for the current workspace.</summary>
internal sealed partial class WorkspaceServices : IAsyncDisposable
{
    /// <summary>Private status folder shared with the local CLI.</summary>
    private readonly string _folder;

    /// <summary>Reads the workspace selections on the Master dispatcher.</summary>
    private readonly Func<WorkspaceTarget[]> _targets;

    /// <summary>Reads the selected host's current paired credentials.</summary>
    private readonly Func<Guid, NodeEndpoint?> _endpoint;

    /// <summary>Serializes the listener and snapshot collection.</summary>
    private readonly Lock _gate = new();

    /// <summary>Current explicit mappings.</summary>
    private readonly Dictionary<PreviewMapping, Forward> _active = [];

    /// <summary>Most recent targets captured on the dispatcher.</summary>
    private WorkspaceTarget[] _known;

    /// <summary>Whether the Master has closed this service.</summary>
    private bool _disposed;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceServices"/> class.</summary>
    /// <param name="folder">Private Master profile.</param>
    /// <param name="targets">Current node and workspace selections.</param>
    /// <param name="endpoint">Paired credential lookup.</param>
    internal WorkspaceServices(string folder, Func<WorkspaceTarget[]> targets, Func<Guid, NodeEndpoint?> endpoint)
    {
        (_folder, _targets, _endpoint) = (folder, targets, endpoint);
        _known = targets();
        PreviewStatus.Write(folder, []);
    }

    /// <summary>Reports changes to mappings and safe connection status.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the owner-controlled node on this computer.</summary>
    internal LocalNode? Local { get; init; }

    /// <summary>Gets the available node and workspace targets.</summary>
    internal WorkspaceTarget[] Targets
    {
        get
        {
            lock (_gate)
            {
                return [.. _known];
            }
        }
    }

    /// <summary>Gets mappings whose listeners are still owned by this Master.</summary>
    internal PreviewMapping[] Active
    {
        get
        {
            lock (_gate)
            {
                return [.. _active.Keys];
            }
        }
    }

    /// <summary>Gets the most recent mapping outcome.</summary>
    internal string Status { get; private set; } = "Choose a workspace and refresh its approved services.";

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Forward[] pending;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            pending = [.. _active.Values];
            foreach (var forward in pending)
            {
                forward.Listener.Stop();
            }
        }

        foreach (var forward in pending)
        {
            await CancelAsync(forward);
        }

        await Task.WhenAll(Array.ConvertAll(pending, static item => item.Work));
    }

    /// <summary>Checks the paired endpoint against this Master's own node.</summary>
    /// <param name="target">Selected node and workspace.</param>
    /// <returns>Whether the local owner manages this workspace.</returns>
    internal bool IsLocal(WorkspaceTarget target) =>
        Local is { } local && target.HostId == local.Id && _endpoint(target.HostId) is { } endpoint
        && endpoint.Fingerprint == local.Endpoint.Fingerprint && Secrets.AreEqual(endpoint.Token, local.Endpoint.Token);

    /// <summary>Changes one local approval after checking the exact selected workspace.</summary>
    /// <param name="target">Selected node and workspace.</param>
    /// <param name="port">Service port.</param>
    /// <param name="allow">Whether to grant access.</param>
    /// <exception cref="IOException">The local owner or selected workspace has changed.</exception>
    internal void SetApproval(WorkspaceTarget target, int port, bool allow)
    {
        _ = RequireTarget(target);
        if (Local is not { } local || !IsLocal(target)
            || !Secrets.AreEqual(PreviewGrants.MasterHash(local.Folder, string.Empty), Secrets.Hash(local.Endpoint.Token)))
        {
            throw new IOException("Only the local node owner can change this approval.");
        }

        PreviewGrants.Set(local.Folder, target.Folder, string.Empty, port, allow);
    }

    /// <summary>Reads registered listening services for the exact selected workspace.</summary>
    /// <param name="target">Selected host and native folder.</param>
    /// <param name="token">Request cancellation.</param>
    /// <returns>Approved active loopback ports.</returns>
    internal async Task<int[]> ListAsync(WorkspaceTarget target, CancellationToken token)
    {
        var endpoint = RequireTarget(target);
        var ports = await PreviewClient.ListAsync(endpoint, target.Folder, token);
        _ = RequireTarget(target);
        return ports;
    }

    /// <summary>Starts one local listener after checking the remote workspace grant.</summary>
    /// <param name="target">Selected workspace.</param>
    /// <param name="remotePort">Owner-registered service port.</param>
    /// <param name="localPort">Requested local port, or zero for automatic allocation.</param>
    /// <param name="token">Startup cancellation.</param>
    /// <returns>The live loopback mapping and whether this request created it.</returns>
    /// <exception cref="IOException">The service is unavailable or a local port is already owned.</exception>
    internal async Task<(PreviewMapping Mapping, bool Created)> OpenAsync(WorkspaceTarget target, int remotePort, int localPort, CancellationToken token)
    {
        if (remotePort is < 1 or > ushort.MaxValue || localPort is < 0 or > ushort.MaxValue)
        {
            throw new IOException("Choose a service port and a local port between 1 and 65535, or zero for an automatic local port.");
        }

        var endpoint = RequireTarget(target);
        var ports = await PreviewClient.ListAsync(endpoint, target.Folder, token);
        token.ThrowIfCancellationRequested();
        if (Array.IndexOf(ports, remotePort) < 0)
        {
            throw new IOException("The owner has not approved a listening service at this workspace and port.");
        }

        _ = RequireTarget(target);
        Forward forward;
        lock (_gate)
        {
            RequireOpen();
            var existing = Find(target, remotePort);
            if (existing is not null)
            {
                return localPort == 0 || existing.LocalPort == localPort
                    ? (existing, false)
                    : throw new IOException("This workspace service already has a local forward. Close it before choosing another port.");
            }

            forward = Create(target, endpoint, remotePort, localPort);
            Remember(forward);
            forward.Work = RunAsync(forward);
            Status = $"Forwarding {target.HostName} port {remotePort} through {forward.Mapping.Url}.";
        }

        Notify();
        return (forward.Mapping, true);
    }

    /// <summary>Closes only the exact mapping still owned by this Master.</summary>
    /// <param name="mapping">Selected active listener.</param>
    /// <returns>Transport and client shutdown.</returns>
    internal async Task CloseAsync(PreviewMapping mapping)
    {
        Forward? forward;
        lock (_gate)
        {
            _ = _active.TryGetValue(mapping, out forward);
            forward?.Listener.Stop();
        }

        if (forward is null)
        {
            return;
        }

        await CancelAsync(forward);
        await forward.Work;
    }

    /// <summary>Revokes mappings whose exact workspace is no longer selected.</summary>
    internal void Refresh()
    {
        var current = _targets();
        Forward[] stale;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _known = current;
            var lost = new List<Forward>();
            foreach (var forward in _active.Values)
            {
                if (Array.IndexOf(current, forward.Target) >= 0)
                {
                    continue;
                }

                forward.Listener.Stop();
                lost.Add(forward);
            }

            stale = [.. lost];
        }

        foreach (var forward in stale)
        {
            _ = CloseAsync(forward.Mapping);
        }

        Notify();
    }

    /// <summary>Creates a listener that can only accept local IPv4 connections.</summary>
    /// <param name="target">Approved workspace.</param>
    /// <param name="endpoint">Pinned host identity.</param>
    /// <param name="remotePort">Remote service.</param>
    /// <param name="localPort">Requested local listener.</param>
    /// <returns>The bound forward.</returns>
    /// <exception cref="IOException">Another process owns the selected port.</exception>
    private static Forward Create(WorkspaceTarget target, NodeEndpoint endpoint, int remotePort, int localPort)
    {
        var listener = new TcpListener(IPAddress.Loopback, localPort) { ExclusiveAddressUse = true };
        try
        {
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            return new(target, endpoint, new(target.HostId, target.HostName, target.Folder, remotePort, port), listener);
        }
        catch (SocketException error)
        {
            listener.Stop();
            throw new IOException("The selected local port is unavailable. Choose another port or automatic allocation.", error);
        }
    }

    /// <summary>Resolves only a current exact workspace selection.</summary>
    /// <param name="target">Requested workspace.</param>
    /// <returns>Its paired endpoint.</returns>
    /// <exception cref="IOException">The target was removed, changed or disconnected.</exception>
    private NodeEndpoint RequireTarget(WorkspaceTarget target)
    {
        Refresh();
        lock (_gate)
        {
            RequireOpen();
            return Array.IndexOf(_known, target) >= 0 && target.HostId != Guid.Empty && !string.IsNullOrWhiteSpace(target.Folder)
                ? _endpoint(target.HostId) ?? throw new IOException("The selected computer is disconnected.")
                : throw new IOException("Select a current node and workspace before forwarding.");
        }
    }

    /// <summary>Locates an existing mapping for one workspace service.</summary>
    /// <param name="target">Exact workspace.</param>
    /// <param name="port">Remote service.</param>
    /// <returns>The mapping if present.</returns>
    private PreviewMapping? Find(WorkspaceTarget target, int port)
    {
        foreach (var forward in _active.Values)
        {
            if (forward.Target == target && forward.Mapping.RemotePort == port)
            {
                return forward.Mapping;
            }
        }

        return null;
    }

    /// <summary>Commits a listener before starting its asynchronous lifetime.</summary>
    /// <param name="forward">Newly bound listener.</param>
    private void Remember(Forward forward)
    {
        _active.Add(forward.Mapping, forward);
        try
        {
            WriteStatus();
        }
        catch
        {
            _ = _active.Remove(forward.Mapping);
            forward.Dispose();
            throw;
        }
    }

    /// <summary>Writes the exact live mapping list for the local status command.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteStatus() => PreviewStatus.Write(_folder, [.. _active.Keys]);

    /// <summary>Raises UI notifications on the Master dispatcher.</summary>
    private void Notify()
    {
        if (Changed is not { } changed)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            changed(this, EventArgs.Empty);
            return;
        }

        Dispatcher.UIThread.Post(static state => ((WorkspaceServices)state!).Changed?.Invoke(state, EventArgs.Empty), this);
    }

    /// <summary>Rejects operations after shutdown.</summary>
    /// <exception cref="ObjectDisposedException">The Master has closed the manager.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RequireOpen() => ObjectDisposedException.ThrowIf(_disposed, this);
}
