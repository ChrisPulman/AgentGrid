// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Opens encrypted links to nodes and presents credentials.</summary>
internal static class NodeConnector
{
    /// <summary>How long a node may take to check credentials.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>Exchanges a pairing ticket for a lasting token.</summary>
    /// <param name="ticket">The ticket.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The node's answer, which holds the token, and the address that worked.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<(Acceptance Acceptance, string Host)> PairAsync(PairingTicket ticket, CancellationToken cancellationToken) =>
        PairAsync(ticket, 0, cancellationToken);

    /// <summary>Exchanges a ticket directly or via a local authenticated relay.</summary>
    /// <param name="ticket">The one-use pairing ticket.</param>
    /// <param name="relayPort">Fallback loopback relay port, or zero.</param>
    /// <param name="cancellationToken">Stops pairing.</param>
    /// <returns>The paired identity and address.</returns>
    internal static async Task<(Acceptance Acceptance, string Host)> PairAsync(PairingTicket ticket, int relayPort, CancellationToken cancellationToken)
    {
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: true, ticket.Code, Environment.MachineName, Guid.Empty);
        var endpoint = new NodeEndpoint(ticket.Hosts, ticket.Port, ticket.Fingerprint, string.Empty) { RelayPort = relayPort };
        await using var link = await OpenAsync(endpoint, greeting, cancellationToken).ConfigureAwait(false);
        return (link.Acceptance, link.Host);
    }

    /// <summary>Pairs a host that was found in the local network. Both sides prove that they know the short code, so nobody between them can take part.</summary>
    /// <param name="neighbor">The host.</param>
    /// <param name="shortCode">The code that the host shows.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The node's answer, which holds the token.</returns>
    /// <exception cref="AuthenticationException">The host does not know the code.</exception>
    internal static async Task<Acceptance> PairAsync(Neighbor neighbor, string shortCode, CancellationToken cancellationToken)
    {
        var (master, host) = await Task.Run(() => ShortCode.Prove(shortCode, neighbor.Fingerprint), cancellationToken).ConfigureAwait(false);
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: true, master, Environment.MachineName, Guid.Empty);
        await using var link = await OpenAsync(new([neighbor.Address], neighbor.Port, neighbor.Fingerprint, string.Empty), greeting, cancellationToken).ConfigureAwait(false);
        return Secrets.AreEqual(link.Acceptance.Proof, host)
            ? link.Acceptance
            : throw new AuthenticationException($"{neighbor.Address} did not prove that it knows the code. It may be another computer than you think, so it was not added.");
    }

    /// <summary>Opens a link with a token.</summary>
    /// <param name="endpoint">The host.</param>
    /// <param name="linkId">What stays the same when the caller connects again.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The open link.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<OpenLink> ConnectAsync(NodeEndpoint endpoint, Guid linkId, CancellationToken cancellationToken) =>
        OpenAsync(endpoint, new(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, linkId), cancellationToken);

    /// <summary>Finds the node and presents credentials. Only one connection does so, because a pairing code works once.</summary>
    /// <param name="endpoint">The host.</param>
    /// <param name="greeting">The credentials.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The open link.</returns>
    /// <exception cref="IOException">The host did not answer in time.</exception>
    private static async Task<OpenLink> OpenAsync(NodeEndpoint endpoint, Greeting greeting, CancellationToken cancellationToken)
    {
        var channel = await HostFinder.FindAsync(endpoint, cancellationToken).ConfigureAwait(false);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        try
        {
            var kind = channel.Relayed && !greeting.IsPairing ? MessageKind.RelayHello : MessageKind.Hello;
            await Handshake.SendAsync(channel.Stream, kind, greeting, WireCodec.WriteGreeting, deadline.Token).ConfigureAwait(false);
            return new(channel, await ReadAnswerAsync(channel.Stream, deadline.Token).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new IOException($"{channel.Host} accepted the connection, but AgentGrid there did not answer.", exception);
            }

            throw;
        }
    }

    /// <summary>Reads the node's answer to the credentials.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The acceptance.</returns>
    /// <exception cref="AuthenticationException">The node refused the credentials.</exception>
    /// <exception cref="IOException">The node closed the link.</exception>
    private static async Task<Acceptance> ReadAnswerAsync(SslStream stream, CancellationToken cancellationToken)
    {
        var (kind, payload) = await Handshake.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
        return kind switch
        {
            MessageKind.Welcome => WireCodec.ReadAcceptance(payload),
            MessageKind.Refused => throw new AuthenticationException(new WireReader(payload).ReadString()),
            MessageKind.None => throw new IOException("The node closed the connection."),
            _ => throw new AuthenticationException("The node gave an unexpected answer."),
        };
    }
}
