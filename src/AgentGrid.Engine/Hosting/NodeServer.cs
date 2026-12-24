// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Hosting;

/// <summary>Accepts encrypted connections from masters.</summary>
/// <param name="node">The node.</param>
/// <param name="authority">Checks credentials.</param>
/// <param name="certificate">Identifies the node.</param>
internal sealed class NodeServer(NodeServices node, NodeAuthority authority, X509Certificate2 certificate) : IDisposable
{
    /// <summary>The most connections to serve at once.</summary>
    private const int MaxConnections = 64;

    /// <summary>How long a peer may take to present credentials.</summary>
    private static readonly TimeSpan GreetingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Accepts connections.</summary>
    private readonly TcpListener _listener = new(IPAddress.Parse(node.Settings.Current.Address), node.Settings.Current.Port);

    /// <summary>The peers that are connected.</summary>
    private readonly ConcurrentDictionary<CancellationTokenSource, PeerAccess> _peers = [];

    /// <summary>The number of open connections.</summary>
    private int _connections;

    /// <summary>Gets the port in use.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _listener.Dispose();

    /// <summary>Starts listening.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Start() => _listener.Start();

    /// <summary>Accepts connections until stopped.</summary>
    /// <param name="cancellationToken">Stops the server.</param>
    /// <returns>A task that ends with the server.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false), cancellationToken);
            }
            catch (SocketException exception)
            {
                // A peer that gives up while it is being accepted must not stop the server.
                System.Diagnostics.Debug.WriteLine(exception.Message);
            }
        }
    }

    /// <summary>Disconnects the peers that are no longer allowed.</summary>
    internal void DropRevoked()
    {
        foreach (var (ending, access) in _peers)
        {
            if (!authority.IsStillAllowed(access) && _peers.TryRemove(ending, out _))
            {
                _ = ending.CancelAsync();
            }
        }
    }

    /// <summary>Gives a refusal time to arrive before the connection closes.</summary>
    /// <param name="sender">The sender.</param>
    /// <param name="ending">Ends the connection.</param>
    /// <returns>A task that ends when the message is sent.</returns>
    private static async Task SendLastAsync(FrameSender sender, CancellationTokenSource ending)
    {
        ending.CancelAfter(TimeSpan.FromSeconds(1));
        await sender.RunAsync(ending.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Serves one connection. A broken connection never affects the others.</summary>
    /// <param name="client">The socket.</param>
    /// <param name="cancellationToken">Stops the server.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServeAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            using (client)
            {
                if (Interlocked.Increment(ref _connections) > MaxConnections)
                {
                    return;
                }

                client.NoDelay = true;
                await using var stream = new SslStream(client.GetStream());
                await GreetAsync(stream, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
        finally
        {
            _ = Interlocked.Decrement(ref _connections);
        }
    }

    /// <summary>Checks the peer's credentials and serves it when they are good.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="cancellationToken">Stops the server.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task GreetAsync(SslStream stream, CancellationToken cancellationToken)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ending.CancelAfter(GreetingTimeout);
        await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, ending.Token).ConfigureAwait(false);
        using var reader = new FrameReader(stream);
        if (!await reader.ReadAsync(ending.Token).ConfigureAwait(false) || reader.Kind != MessageKind.Hello)
        {
            return;
        }

        var problem = authority.Check(WireCodec.ReadGreeting(reader.Payload), out var token, out var access);
        using var sender = new FrameSender(stream);
        if (problem.Length > 0)
        {
            sender.Send(MessageKind.Refused, problem, static (buffer, reason) => buffer.WriteString(reason));
            await SendLastAsync(sender, ending).ConfigureAwait(false);
            return;
        }

        ending.CancelAfter(Timeout.InfiniteTimeSpan);
        reader.MaxPayload = ProtocolLimits.MaxPayload;

        // The addresses may have changed since the start, or the network was not there yet.
        var identity = node.Identity with { Addresses = HostAddresses.Find(((IPEndPoint)_listener.LocalEndpoint).Address.ToString()) };
        sender.Send(MessageKind.Welcome, new Acceptance(identity, token), WireCodec.WriteAcceptance);
        await ServePeerAsync(access, reader, sender, ending).ConfigureAwait(false);
    }

    /// <summary>Reads and writes until either side ends.</summary>
    /// <param name="access">What the peer may do.</param>
    /// <param name="reader">The reader.</param>
    /// <param name="sender">The sender.</param>
    /// <param name="ending">Ends the connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServePeerAsync(PeerAccess access, FrameReader reader, FrameSender sender, CancellationTokenSource ending)
    {
        var sending = sender.RunAsync(ending.Token);
        _peers[ending] = access;
        try
        {
            await new PeerSession(node, access, reader, sender).RunAsync(ending.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = _peers.TryRemove(ending, out _);
            await ending.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
