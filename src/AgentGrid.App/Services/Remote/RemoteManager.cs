// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Remote;

/// <summary>Keeps approved transports alive for the lifetime of the Master.</summary>
/// <param name="add">Registers a newly paired host.</param>
/// <param name="find">Looks up the current saved identity.</param>
internal sealed class RemoteManager(Action<SavedHost> add, Func<Guid, SavedHost?> find) : IDisposable
{
    /// <summary>One supervised foreground session per host.</summary>
    private readonly Dictionary<Guid, (CancellationTokenSource Stop, Task Work)> _running = [];

    /// <summary>Stops pending enrollment during shutdown.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested)
        {
            return;
        }

        _lifetime.Cancel();
        _running.Clear();
        _lifetime.Dispose();
    }

    /// <summary>Starts a new isolated node only after approval.</summary>
    /// <param name="wsl">Use a distribution instead of an SSH alias.</param>
    /// <param name="name">The selected target.</param>
    /// <param name="binary">Local executable to install or blank for PATH.</param>
    /// <param name="token">User cancellation.</param>
    /// <returns>Registration and pairing.</returns>
    /// <exception cref="IOException">The service or its registered identity could not be verified.</exception>
    internal async Task ConnectAsync(bool wsl, string name, string binary, CancellationToken token)
    {
        using var deadline = Deadline(token);
        var host = new SavedHost(Guid.Empty, name, "127.0.0.1", AllocatePort(), string.Empty, string.Empty)
        {
            RemoteProfile = Guid.NewGuid(),
            RemoteName = name,
            RemoteWsl = wsl,
            RemoteStaged = binary.Length > 0,
        };
        var (child, id, ticket) = await RemoteLaunch.StartAsync(host, binary, true, deadline.Token);
        try
        {
            var saved = await PairAsync(host, ticket!, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            if (saved.Id != id || find(id) is not null)
            {
                throw new IOException("The remote identity is unexpected or already paired.");
            }

            add(saved);
            Watch(saved, child);
        }
        catch
        {
            await RemoteLaunch.EndAsync(child);
            throw;
        }
    }

    /// <summary>Resumes a saved profile with interactive authentication.</summary>
    /// <param name="hostId">Known managed host.</param>
    /// <param name="token">User cancellation.</param>
    /// <returns>The new session.</returns>
    /// <exception cref="IOException">The service or its registered identity could not be verified.</exception>
    internal async Task ReconnectAsync(Guid hostId, CancellationToken token)
    {
        if (find(hostId) is not { } host || host.RemoteProfile == Guid.Empty)
        {
            throw new IOException("Select a managed host that is still paired.");
        }

        await StopAsync(hostId);
        using var deadline = Deadline(token);
        var (child, _, _) = await RemoteLaunch.StartAsync(host, string.Empty, true, deadline.Token);
        if (deadline.IsCancellationRequested || find(hostId)?.RemoteProfile != host.RemoteProfile || _running.ContainsKey(hostId))
        {
            await RemoteLaunch.EndAsync(child);
            throw new IOException("The selected profile changed during connection.");
        }

        Watch(host, child);
    }

    /// <summary>Reopens a previously approved profile without prompting.</summary>
    /// <param name="host">Saved host.</param>
    internal void Restore(SavedHost host)
    {
        if (host.RemoteProfile != Guid.Empty)
        {
            Watch(host, null);
        }
    }

    /// <summary>Stops only the foreground transport this Master started.</summary>
    /// <param name="id">The removed host.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Stop(Guid id) => _ = StopAsync(id);

    /// <summary>Waits for a previous forward to release its port before a manual retry.</summary>
    /// <param name="id">Managed host.</param>
    /// <returns>Shutdown completion.</returns>
    internal async Task StopAsync(Guid id)
    {
        if (!_running.Remove(id, out var session))
        {
            return;
        }

        await session.Stop.CancelAsync();
        await session.Work;
    }

    /// <summary>Asks the system for an unused loopback port.</summary>
    /// <returns>A candidate port for the forward.</returns>
    private static int AllocatePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Allows localhost forwarding to finish starting before pairing.</summary>
    /// <param name="host">New profile.</param>
    /// <param name="ticket">Pinned ticket from the authenticated service.</param>
    /// <param name="token">Enrollment deadline.</param>
    /// <returns>Persistent identity and session token.</returns>
    private static async Task<SavedHost> PairAsync(SavedHost host, PairingTicket ticket, CancellationToken token)
    {
        const int attempts = 20;
        const int interval = 250;
        var attempt = 1;
        while (true)
        {
            try
            {
                var (acceptance, _) = await NodeConnector.PairAsync(ticket, token);
                return host with { Id = acceptance.Node.Id, Name = acceptance.Node.Name, Fingerprint = ticket.Fingerprint, Token = acceptance.Token };
            }
            catch (IOException error) when (error.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused } && attempt < attempts)
            {
                attempt++;
                await Task.Delay(interval, token);
            }
        }
    }

    /// <summary>Reopens interrupted routes with bounded backoff and no additional interactive prompts.</summary>
    /// <param name="host">Persistent identity.</param>
    /// <param name="child">Current transport.</param>
    /// <param name="stop">Lifetime of this profile.</param>
    /// <returns>The supervision loop.</returns>
    private static async Task MonitorAsync(SavedHost host, Process? child, CancellationTokenSource stop)
    {
        const int maximum = 60;
        var seconds = 1;
        using (stop)
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        if (child is null)
                        {
                            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                            deadline.CancelAfter(TimeSpan.FromSeconds(maximum));
                            child = (await RemoteLaunch.StartAsync(host, string.Empty, false, deadline.Token)).Child;
                        }

                        await child.WaitForExitAsync(stop.Token);
                        seconds = 1;
                    }
                    catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
                    {
                        // NodeLink reports the disconnected state. A manual retry can request authentication.
                    }
                    finally
                    {
                        if (child is not null)
                        {
                            await RemoteLaunch.EndAsync(child);
                            child = null;
                        }
                    }

                    await Task.Delay(TimeSpan.FromSeconds(seconds), stop.Token);
                    seconds = Math.Min(seconds + seconds, maximum);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Removed host or Master shutdown.
            }
        }
    }

    /// <summary>Bounds initial setup even when a remote shell is unresponsive.</summary>
    /// <param name="token">Caller cancellation.</param>
    /// <returns>The owned deadline.</returns>
    private CancellationTokenSource Deadline(CancellationToken token)
    {
        const int minutes = 3;
        var limit = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        limit.CancelAfter(TimeSpan.FromMinutes(minutes));
        return limit;
    }

    /// <summary>Begins supervising one approved route.</summary>
    /// <param name="host">Saved metadata.</param>
    /// <param name="child">Initial session if already running.</param>
    private void Watch(SavedHost host, Process? child)
    {
        Stop(host.Id);
        var stop = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _running.Add(host.Id, (stop, MonitorAsync(host, child, stop)));
    }
}
