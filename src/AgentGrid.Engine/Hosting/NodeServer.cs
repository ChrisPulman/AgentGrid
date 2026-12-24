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
    /// <summary>The most callers to listen to at once before they have presented credentials. Known peers do not count, so strangers cannot keep them out.</summary>
    private const int MaxStrangers = 64;

    /// <summary>How long a peer may take to present credentials.</summary>
    private static readonly TimeSpan GreetingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Accepts connections.</summary>
    private readonly TcpListener _listener = new(IPAddress.Parse(node.Settings.Current.Address), node.Settings.Current.Port);

    /// <summary>The peers that are connected.</summary>
    private readonly ConcurrentDictionary<CancellationTokenSource, PeerAccess> _peers = [];

    /// <summary>The number of callers that have not presented credentials.</summary>
    private int _strangers;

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
                client.NoDelay = true;
                await using var stream = new SslStream(client.GetStream());
                using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (await GreetAsync(stream, ending).ConfigureAwait(false) is { } peer)
                {
                    await ServePeerAsync(peer.Access, peer.LinkId, stream, ending).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Lets a caller present its credentials, unless too many strangers are doing so.</summary>
    /// <param name="stream">The stream of the connection.</param>
    /// <param name="ending">Ends the connection.</param>
    /// <returns>Who it is, or <see langword="null"/> when it was refused.</returns>
    private async Task<(PeerAccess Access, Guid LinkId)?> GreetAsync(SslStream stream, CancellationTokenSource ending)
    {
        try
        {
            if (Interlocked.Increment(ref _strangers) > MaxStrangers)
            {
                return null;
            }

            ending.CancelAfter(GreetingTimeout);
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, ending.Token).ConfigureAwait(false);
            return await IdentifyAsync(stream, ending.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = Interlocked.Decrement(ref _strangers);
        }
    }

    /// <summary>Checks the credentials of a caller and answers it.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="cancellationToken">Stops the exchange.</param>
    /// <returns>Who it is, or <see langword="null"/> when it was refused.</returns>
    private async Task<(PeerAccess Access, Guid LinkId)?> IdentifyAsync(SslStream stream, CancellationToken cancellationToken)
    {
        var (kind, payload) = await Handshake.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        if (kind != MessageKind.Hello)
        {
            return null;
        }

        var greeting = WireCodec.ReadGreeting(payload);
        var problem = authority.Check(greeting, out var token, out var access);
        if (problem.Length > 0)
        {
            await Handshake.SendAsync(stream, MessageKind.Refused, problem, static (buffer, reason) => buffer.WriteString(reason), cancellationToken).ConfigureAwait(false);
            return null;
        }

        // The addresses may have changed since the start, or the network was not there yet.
        var identity = node.Identity with { Addresses = HostAddresses.Find(((IPEndPoint)_listener.LocalEndpoint).Address.ToString()) };
        await Handshake.SendAsync(stream, MessageKind.Welcome, new Acceptance(identity, token), WireCodec.WriteAcceptance, cancellationToken).ConfigureAwait(false);
        return (access, greeting.LinkId);
    }

    /// <summary>Reads and writes until either side ends, or the peer is silent for too long.</summary>
    /// <param name="access">What the peer may do.</param>
    /// <param name="linkId">What stays the same when the peer connects again.</param>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="ending">Ends the connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServePeerAsync(PeerAccess access, Guid linkId, SslStream stream, CancellationTokenSource ending)
    {
        using var reader = new FrameReader(stream) { Watch = ending };
        using var sender = new FrameSender(stream);
        _peers[ending] = access;
        try
        {
            ending.CancelAfter(ProtocolLimits.SilenceLimit);
            await new PeerSession(node, access, linkId, reader, sender).RunAsync(ending).ConfigureAwait(false);
        }
        finally
        {
            _ = _peers.TryRemove(ending, out _);
        }
    }
}
