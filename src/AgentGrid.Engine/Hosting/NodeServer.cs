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
using AgentGrid.Core.Contracts;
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

    /// <summary>How often to try a new address before going back to the old one.</summary>
    private const int OpenAttempts = 20;

    /// <summary>How long a peer may take to present credentials.</summary>
    private static readonly TimeSpan GreetingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long to wait before accepting again after a problem.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(100);

    /// <summary>How long to wait between these attempts.</summary>
    private static readonly TimeSpan OpenPause = TimeSpan.FromMilliseconds(5);

    /// <summary>The peers that are connected.</summary>
    private readonly ConcurrentDictionary<CancellationTokenSource, PeerAccess> _peers = [];

    /// <summary>The paired device sessions shared with local owner programs.</summary>
    private readonly DevicePresenceWriter _presence = new(authority.Folder);

    /// <summary>The number of callers from other machines that have not presented credentials.</summary>
    private readonly StrongBox<int> _strangers = new();

    /// <summary>The same for callers from this machine. Nobody in the network can keep them out, and a new version of this program has to reach itself.</summary>
    private readonly StrongBox<int> _neighbors = new();

    /// <summary>Accepts connections.</summary>
    private volatile TcpListener _listener = new(IPAddress.Parse(node.Settings.Current.Address), node.Settings.Current.Port);

    /// <summary>What could not be opened again, or <see langword="null"/> while the server listens.</summary>
    private IPEndPoint? _closed;

    /// <summary>Gets a value indicating whether peers can connect.</summary>
    public bool IsListening => _closed is null;

    /// <summary>Gets a value indicating whether peers can connect at the address that the owner has chosen.</summary>
    public bool IsAtChosenAddress { get; private set; } = true;

    /// <summary>Gets the port in use.</summary>
    public int Port => (_closed ?? (IPEndPoint)_listener.LocalEndpoint).Port;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        _presence.Dispose();
        _listener.Dispose();
    }

    /// <summary>Starts listening. While this machine does not have the chosen address, only its own programs reach the node.</summary>
    internal void Start()
    {
        try
        {
            _listener.Start();
        }
        catch (SocketException exception) when (exception.SocketErrorCode == SocketError.AddressNotAvailable)
        {
            // A laptop does not have the address of the office at home. The node looks for it from time to time.
            var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _listener.Dispose();
            _listener = new(IPAddress.Loopback, port);
            _listener.Start();
            IsAtChosenAddress = false;
        }
    }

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
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException or InvalidOperationException)
            {
                // A peer that gives up while it is being accepted must not stop the server, and neither must a new address.
                System.Diagnostics.Debug.WriteLine(exception.Message);
                await Task.Delay(Pause, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Listens on another address with the same port. The connections that are open stay open.</summary>
    /// <param name="address">The address.</param>
    /// <param name="cancellationToken">Stops the change.</param>
    /// <returns>A task that ends when the new address is open, or the old one when that is not possible now.</returns>
    internal async Task ListenAsync(string address, CancellationToken cancellationToken)
    {
        var current = _closed ?? (IPEndPoint)_listener.LocalEndpoint;
        var next = IPAddress.TryParse(address, out var wanted) ? new IPEndPoint(wanted, current.Port) : current;
        if (_closed is null && next.Equals(current))
        {
            IsAtChosenAddress = true;
            return;
        }

        // The old address stays open until the new one is, so that no other program can take the port in between.
        var problem = Open(next);
        if (_closed is null && problem == SocketError.AddressAlreadyInUse)
        {
            // Linux and macOS refuse "every address" while one of them is open. A program that is being started right now
            // keeps the old address open for a moment as well.
            _closed = current;
            _listener.Dispose();
            problem = Open(next);
            for (var attempt = 1; problem == SocketError.AddressAlreadyInUse && attempt < OpenAttempts; attempt++)
            {
                await Task.Delay(OpenPause, cancellationToken).ConfigureAwait(false);
                problem = Open(next);
            }
        }

        if (_closed is not null)
        {
            _ = Open(current);
        }

        IsAtChosenAddress = problem == SocketError.Success;
    }

    /// <summary>Listens for the programs of this machine when the machine has lost the chosen address. The node looks for that from time to time.</summary>
    internal void LeaveMissingAddress()
    {
        if (_closed is null && _listener.LocalEndpoint is IPEndPoint current && !HostAddresses.IsHere(current.Address)
            && Open(new(IPAddress.Loopback, current.Port)) == SocketError.Success)
        {
            IsAtChosenAddress = false;
        }
    }

    /// <summary>Tells the peers when this machine has other addresses than before. One that is missing at the moment stays on the list.</summary>
    internal void UpdateAddresses()
    {
        var chosen = HostAddresses.Locate(node.Settings.Current.Address);
        var listening = (_closed ?? (IPEndPoint)_listener.LocalEndpoint).Address;
        var isMissing = !IsAtChosenAddress && IPAddress.IsLoopback(listening) && IPAddress.TryParse(chosen, out var wanted) && !HostAddresses.IsHere(wanted);
        var address = isMissing ? chosen : listening.ToString();
        var addresses = HostAddresses.Find(address, node.Settings.Current.IsPrivate);
        if (!node.Addresses.Value.AsSpan().SequenceEqual(addresses))
        {
            node.Addresses.Value = addresses;
        }
    }

    /// <summary>Disconnects the peers that are no longer allowed.</summary>
    internal void DropRevoked()
    {
        foreach (var (ending, access) in _peers)
        {
            if (authority.IsStillAllowed(access) || !_peers.TryRemove(ending, out _))
            {
                continue;
            }

            _presence.Remove(ending);
            _ = ending.CancelAsync();
        }

        _presence.Refresh();
    }

    /// <summary>Checks whether a greeting belongs to a Master rather than a provider or grid peer.</summary>
    /// <param name="access">The authenticated authority.</param>
    /// <returns>Whether the session may use device-only greetings.</returns>
    private static bool IsDevice(PeerAccess access) => access.Role == PeerRole.Master && !access.IsProviderLink;

    /// <summary>Checks whether a caller is a program on this machine.</summary>
    /// <param name="socket">The connection.</param>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsFromHere(Socket socket) =>
        socket is { RemoteEndPoint: IPEndPoint caller, LocalEndPoint: IPEndPoint called } && caller.Address.Equals(called.Address);

    /// <summary>Writes what everybody in the network may know.</summary>
    /// <param name="buffer">The target.</param>
    /// <param name="identity">Who this node is.</param>
    private static void WriteAbout(FrameBuffer buffer, NodeIdentity identity)
    {
        buffer.WriteString(identity.Name);
        buffer.WriteString(identity.Platform);
    }

    /// <summary>Opens a port and closes the one before.</summary>
    /// <param name="endpoint">The address and the port.</param>
    /// <returns>Why it did not work.</returns>
    private SocketError Open(IPEndPoint endpoint)
    {
        var listener = new TcpListener(endpoint);
        try
        {
            listener.Start();
        }
        catch (SocketException exception)
        {
            listener.Dispose();
            return exception.SocketErrorCode;
        }

        var old = _listener;
        _listener = listener;
        _closed = null;
        old.Dispose();
        return SocketError.Success;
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
                if (!IsOpenFor(client.Client))
                {
                    return;
                }

                client.NoDelay = true;
                await using var stream = new SslStream(client.GetStream());
                using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (await GreetAsync(stream, IsFromHere(client.Client) ? _neighbors : _strangers, ending).ConfigureAwait(false) is { } peer)
                {
                    await ServeAuthenticatedAsync(peer, client.Client, stream, ending).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Tracks authenticated sessions until their streams close, including preview-only connections.</summary>
    /// <param name="peer">The authenticated greeting.</param>
    /// <param name="socket">The TCP path.</param>
    /// <param name="stream">The TLS stream.</param>
    /// <param name="ending">The session lifetime.</param>
    /// <returns>The session task.</returns>
    private async Task ServeAuthenticatedAsync((PeerAccess Access, Guid LinkId, bool Preview, bool Relay) peer, Socket socket, SslStream stream, CancellationTokenSource ending)
    {
        _peers[ending] = peer.Access;
        _presence.Add(ending, peer.Access, socket, peer.Relay);
        try
        {
            if (!authority.IsStillAllowed(peer.Access))
            {
                return;
            }

            if (peer.Preview)
            {
                await Previews.PreviewSession.RunAsync(authority.Folder, peer.Access.Hash, Port, stream, ending).ConfigureAwait(false);
            }
            else
            {
                await ServePeerAsync(peer.Access, peer.LinkId, stream, ending).ConfigureAwait(false);
            }
        }
        finally
        {
            _presence.Remove(ending);
            _ = _peers.TryRemove(ending, out _);
        }
    }

    /// <summary>Checks whether the owner lets callers in over the network that a connection comes from.</summary>
    /// <param name="socket">The connection.</param>
    /// <returns>Whether they do.</returns>
    private bool IsOpenFor(Socket socket) =>
        !node.Settings.Current.IsPrivate || (socket.LocalEndPoint is IPEndPoint called && HostAddresses.IsPrivate(called.Address));

    /// <summary>Lets a caller present its credentials, unless too many strangers are doing so.</summary>
    /// <param name="stream">The stream of the connection.</param>
    /// <param name="strangers">The number of callers like this one.</param>
    /// <param name="ending">Ends the connection.</param>
    /// <returns>Who it is, or <see langword="null"/> when it was refused.</returns>
    private async Task<(PeerAccess Access, Guid LinkId, bool Preview, bool Relay)?> GreetAsync(SslStream stream, StrongBox<int> strangers, CancellationTokenSource ending)
    {
        try
        {
            if (Interlocked.Increment(ref strangers.Value) > MaxStrangers)
            {
                return null;
            }

            ending.CancelAfter(GreetingTimeout);
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, ending.Token).ConfigureAwait(false);
            return await IdentifyAsync(stream, ending.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = Interlocked.Decrement(ref strangers.Value);
        }
    }

    /// <summary>Checks the credentials of a caller and answers it.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="cancellationToken">Stops the exchange.</param>
    /// <returns>Who it is, or <see langword="null"/> when it was refused.</returns>
    private async Task<(PeerAccess Access, Guid LinkId, bool Preview, bool Relay)?> IdentifyAsync(SslStream stream, CancellationToken cancellationToken)
    {
        var (kind, payload) = await Handshake.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        if (kind == MessageKind.Who)
        {
            // Somebody in the network looks for computers to pair with. They still need the code.
            await Handshake.SendAsync(stream, MessageKind.About, node.Identity, WriteAbout, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var preview = kind == MessageKind.PreviewHello;
        var relay = kind == MessageKind.RelayHello;
        if (kind is not (MessageKind.PreviewHello or MessageKind.RelayHello or MessageKind.Hello))
        {
            return null;
        }

        var greeting = WireCodec.ReadGreeting(payload);
        var restricted = kind != MessageKind.Hello;
        if (restricted && greeting.IsPairing)
        {
            return null;
        }

        var problem = authority.Check(greeting, out var grant, out var access);
        if (restricted && !IsDevice(access))
        {
            return null;
        }

        if (problem.Length > 0)
        {
            await Handshake.SendAsync(stream, MessageKind.Refused, problem, static (buffer, reason) => buffer.WriteString(reason), cancellationToken).ConfigureAwait(false);
            return null;
        }

        // The addresses may have changed since the start, or the network was not there yet.
        UpdateAddresses();
        var identity = node.Identity with { Addresses = node.Addresses.Value };
        var acceptance = new Acceptance(identity, grant.Token, ProtocolLimits.Version) { Proof = grant.Proof };
        await Handshake.SendAsync(stream, MessageKind.Welcome, acceptance, WireCodec.WriteAcceptance, cancellationToken).ConfigureAwait(false);
        return (access, greeting.LinkId, preview, relay);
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
