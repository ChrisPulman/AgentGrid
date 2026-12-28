// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Hosting;

/// <summary>Publishes only authenticated, remote Master sessions in the node's private profile.</summary>
/// <param name="folder">The node profile.</param>
/// <param name="timeProvider">The clock, or the system clock.</param>
internal sealed class DevicePresenceWriter(string folder, TimeProvider? timeProvider = null) : IDisposable
{
    /// <summary>How long a snapshot survives a stalled writer.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);

    /// <summary>Serializes session changes and snapshot replacement.</summary>
    private readonly Lock _gate = new();

    /// <summary>The sessions, including duplicates from the same paired device.</summary>
    private readonly Dictionary<CancellationTokenSource, (string Hash, string Transport)> _sessions = [];

    /// <summary>Whether a snapshot exists that this writer must remove.</summary>
    private bool _published;

    /// <summary>Whether the writer has stopped.</summary>
    private bool _disposed;

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _sessions.Clear();
            PublishCore();
        }
    }

    /// <summary>Registers one authenticated session.</summary>
    /// <param name="ending">The session lifetime.</param>
    /// <param name="access">Its authority.</param>
    /// <param name="socket">The actual TCP path.</param>
    /// <param name="relay">Whether the authenticated greeting identified a relay path.</param>
    internal void Add(CancellationTokenSource ending, PeerAccess access, Socket socket, bool relay)
    {
        if (access.Role != PeerRole.Master || access.IsOwn || access.IsProviderLink)
        {
            return;
        }

        lock (_gate)
        {
            if (!_disposed)
            {
                _sessions[ending] = (access.Hash, Transport(socket, relay));
                PublishCore();
            }
        }
    }

    /// <summary>Removes one session without disconnecting other sessions of the device.</summary>
    /// <param name="ending">The session.</param>
    internal void Remove(CancellationTokenSource ending)
    {
        lock (_gate)
        {
            if (_sessions.Remove(ending))
            {
                PublishCore();
            }
        }
    }

    /// <summary>Refreshes the short-lived snapshot while paired clients remain connected.</summary>
    internal void Refresh()
    {
        lock (_gate)
        {
            PublishCore();
        }
    }

    /// <summary>Labels the authenticated connection without saving network addresses.</summary>
    /// <param name="socket">The TCP connection.</param>
    /// <param name="relay">Whether it traverses the relay.</param>
    /// <returns>The transport label.</returns>
    private static string Transport(Socket socket, bool relay)
    {
        if (relay)
        {
            return "Relay + TLS";
        }

        if (socket.RemoteEndPoint is IPEndPoint remote && IPAddress.IsLoopback(remote.Address))
        {
            return "Loopback TCP + TLS";
        }

        return socket.RemoteEndPoint is IPEndPoint peer && HostAddresses.IsPrivate(peer.Address) ? "Private TCP + TLS" : "Direct TCP + TLS";
    }

    /// <summary>Atomically publishes a bounded lifetime; storage failure never breaks a connection.</summary>
    private void PublishCore()
    {
        try
        {
            var path = Path.Combine(folder, DevicePresence.FileName);
            if (_sessions.Count == 0)
            {
                if (_published)
                {
                    File.Delete(path);
                    _published = false;
                }

                return;
            }

            using var process = Process.GetCurrentProcess();
            var expires = (timeProvider ?? TimeProvider.System).GetUtcNow() + Lifetime;
            var content = new StringBuilder().Append(string.Create(CultureInfo.InvariantCulture, $"{expires.Ticks}\n{Environment.ProcessId}|{process.StartTime.ToUniversalTime().Ticks}\n"));
            foreach (var (hash, transport) in _sessions.Values)
            {
                _ = content.Append(hash).Append('|').Append(transport).Append('\n');
            }

            PrivateFile.Write(path, Encoding.UTF8.GetBytes(content.ToString()));
            _published = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine(exception.Message);
        }
    }
}
