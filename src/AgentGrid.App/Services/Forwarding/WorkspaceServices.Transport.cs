// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using AgentGrid.Core.Client;

namespace AgentGrid.App.Services.Forwarding;

/// <summary>Relays local streams through authenticated per-workspace node sessions.</summary>
internal sealed partial class WorkspaceServices
{
    /// <summary>Bounds browser connections per explicit forward.</summary>
    private const int MaximumClients = 32;

    /// <summary>Stops a session even if another close operation has already completed it.</summary>
    /// <param name="forward">The owned listener.</param>
    /// <returns>Cancellation completion.</returns>
    private static async Task CancelAsync(Forward forward)
    {
        try
        {
            await forward.Stop.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // The loop already completed its own cleanup.
        }
    }

    /// <summary>Relays one browser connection with no persistence beyond its mapping.</summary>
    /// <param name="forward">Approved listener.</param>
    /// <param name="client">Accepted local connection.</param>
    /// <returns>The stream lifetime.</returns>
    private static async Task RelayAsync(Forward forward, TcpClient client)
    {
        using (client)
        {
            if (forward.Workers.Count >= MaximumClients)
            {
                return;
            }

            try
            {
                client.NoDelay = true;
                await using var stream = client.GetStream();
                await PreviewClient.ForwardAsync(forward.Endpoint, forward.Target.Folder, forward.Mapping.RemotePort, stream, forward.Stop.Token);
            }
            catch (Exception error) when (error is IOException or SocketException or System.Security.Authentication.AuthenticationException
                or OperationCanceledException or ObjectDisposedException or InvalidDataException)
            {
                // A browser tab may close at any time. The grant monitor independently closes a lost route.
            }
        }
    }

    /// <summary>Accepts only local connections and bounds their number.</summary>
    /// <param name="forward">The explicit listener.</param>
    /// <returns>The accept loop.</returns>
    private static async Task AcceptAsync(Forward forward)
    {
        while (!forward.Stop.IsCancellationRequested)
        {
            var client = await forward.Listener.AcceptTcpClientAsync(forward.Stop.Token);
            _ = forward.Workers.RemoveAll(static task => task.IsCompleted);
            forward.Workers.Add(RelayAsync(forward, client));
        }
    }

    /// <summary>Observes a loop whose sibling already requested shutdown.</summary>
    /// <param name="work">The completed or cancelled loop.</param>
    /// <returns>Completion.</returns>
    private static async Task ObserveAsync(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The session outcome is recorded by the owning run loop.
        }
    }

    /// <summary>Rechecks the grant and listener so idle browser tabs cannot retain revoked access.</summary>
    /// <param name="forward">Explicit scope.</param>
    /// <returns>The authorization monitor.</returns>
    /// <exception cref="IOException">The workspace, host or grant is no longer available.</exception>
    private async Task MonitorAsync(Forward forward)
    {
        const int seconds = 1;
        const int timeout = 5;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(forward.Stop.Token))
        {
            lock (_gate)
            {
                if (_disposed || Array.IndexOf(_known, forward.Target) < 0)
                {
                    throw new IOException("The workspace is no longer selected.");
                }
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(forward.Stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(timeout));
            var ports = await PreviewClient.ListAsync(forward.Endpoint, forward.Target.Folder, deadline.Token);
            if (Array.IndexOf(ports, forward.Mapping.RemotePort) < 0)
            {
                throw new IOException("The service is no longer listening or its owner revoked access.");
            }
        }
    }

    /// <summary>Owns one listener until its scope, connection or permission ends.</summary>
    /// <param name="forward">Listener and owned connections.</param>
    /// <returns>The complete shutdown task.</returns>
    private async Task RunAsync(Forward forward)
    {
        await Task.Yield();
        var accepting = AcceptAsync(forward);
        var monitoring = MonitorAsync(forward);
        var detail = "The local forward was closed.";
        try
        {
            await await Task.WhenAny(accepting, monitoring);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!forward.Stop.IsCancellationRequested)
            {
                detail = "The forward closed because the workspace, service, connection or permission became unavailable. Refresh the service list to reconnect.";
            }
        }
        finally
        {
            forward.Listener.Stop();
            await CancelAsync(forward);
            await ObserveAsync(accepting);
            await ObserveAsync(monitoring);
            await Task.WhenAll(forward.Workers);
            Finish(forward, detail);
            forward.Dispose();
        }
    }

    /// <summary>Publishes a mapping removal after its streams have ended.</summary>
    /// <param name="forward">The owned listener.</param>
    /// <param name="detail">Safe outcome.</param>
    private void Finish(Forward forward, string detail)
    {
        lock (_gate)
        {
            _ = _active.Remove(forward.Mapping);
            Status = detail;
            try
            {
                WriteStatus();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Status = "The forward closed, but its local CLI status could not be updated. Check the Master profile permissions.";
            }
        }

        Notify();
    }

    /// <summary>Resources belonging to one local listener.</summary>
    /// <param name="target">Workspace scope.</param>
    /// <param name="endpoint">Pinned node.</param>
    /// <param name="mapping">Public metadata.</param>
    /// <param name="listener">Bound IPv4 loopback listener.</param>
    private sealed class Forward(WorkspaceTarget target, NodeEndpoint endpoint, PreviewMapping mapping, TcpListener listener) : IDisposable
    {
        /// <summary>Gets the selected workspace.</summary>
        public WorkspaceTarget Target { get; } = target;

        /// <summary>Gets the paired endpoint.</summary>
        public NodeEndpoint Endpoint { get; } = endpoint;

        /// <summary>Gets the public mapping.</summary>
        public PreviewMapping Mapping { get; } = mapping;

        /// <summary>Gets the local listener.</summary>
        public TcpListener Listener { get; } = listener;

        /// <summary>Gets the session cancellation.</summary>
        public CancellationTokenSource Stop { get; } = new();

        /// <summary>Gets tasks that must finish before cancellation is disposed.</summary>
        public List<Task> Workers { get; } = [];

        /// <summary>Gets or sets the entire listener lifetime.</summary>
        public Task Work { get; set; } = Task.CompletedTask;

        /// <inheritdoc/>
        public void Dispose()
        {
            Listener.Dispose();
            Stop.Dispose();
        }
    }
}
