// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Opens encrypted links to nodes and presents credentials.</summary>
internal static class NodeConnector
{
    /// <summary>How long a node may take to answer.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    /// <summary>Exchanges a pairing ticket for a lasting token.</summary>
    /// <param name="ticket">The ticket.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The node's answer, which holds the token.</returns>
    internal static async Task<Acceptance> PairAsync(PairingTicket ticket, CancellationToken cancellationToken)
    {
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: true, ticket.Code, Environment.MachineName);
        await using var link = await OpenAsync(ticket.Host, ticket.Port, ticket.Fingerprint, greeting, cancellationToken).ConfigureAwait(false);
        return link.Acceptance;
    }

    /// <summary>Opens a link with a token, using the first address that works.</summary>
    /// <param name="endpoint">The host.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The open link.</returns>
    /// <exception cref="IOException">The host has no address that other machines can use.</exception>
    internal static async Task<OpenLink> ConnectAsync(NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName);
        Exception problem = new IOException("This host only accepts connections from its own machine.");
        foreach (var host in endpoint.Hosts)
        {
            try
            {
                return await OpenAsync(host, endpoint.Port, endpoint.Fingerprint, greeting, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or SocketException or AuthenticationException or InvalidDataException)
            {
                problem = exception;
            }
        }

        ExceptionDispatchInfo.Throw(problem);
        throw problem;
    }

    /// <summary>Connects, verifies the node and presents credentials.</summary>
    /// <param name="host">The address.</param>
    /// <param name="port">The port.</param>
    /// <param name="fingerprint">The certificate to expect.</param>
    /// <param name="greeting">The credentials.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The open link.</returns>
    /// <exception cref="IOException">The host did not answer in time.</exception>
    private static async Task<OpenLink> OpenAsync(
        string host,
        int port,
        string fingerprint,
        Greeting greeting,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        var client = new TcpClient { NoDelay = true };
        SslStream? stream = null;
        FrameReader? reader = null;
        try
        {
            await client.ConnectAsync(host, port, deadline.Token).ConfigureAwait(false);
            stream = new(client.GetStream());
            await stream.AuthenticateAsClientAsync(CreateOptions(fingerprint), deadline.Token).ConfigureAwait(false);
            await SendGreetingAsync(stream, greeting, deadline.Token).ConfigureAwait(false);
            reader = new(stream) { MaxPayload = ProtocolLimits.MaxPayload };
            return new(client, stream, reader, await ReadAnswerAsync(reader, deadline.Token).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            reader?.Dispose();
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            client.Dispose();
            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new IOException("The host did not answer in time.", exception);
            }

            throw;
        }
    }

    /// <summary>Creates TLS settings that trust only the pinned certificate.</summary>
    /// <param name="fingerprint">The certificate to expect.</param>
    /// <returns>The settings.</returns>
    private static SslClientAuthenticationOptions CreateOptions(string fingerprint) => new()
    {
        TargetHost = "agentgrid",
        EnabledSslProtocols = SslProtocols.None,
        RemoteCertificateValidationCallback = (_, certificate, _, _) => CertificatePin.Matches(certificate, fingerprint),
    };

    /// <summary>Sends the credentials.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="greeting">The credentials.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the credentials are sent.</returns>
    private static async Task SendGreetingAsync(SslStream stream, Greeting greeting, CancellationToken cancellationToken)
    {
        using var buffer = new FrameBuffer();
        var start = buffer.BeginFrame(MessageKind.Hello);
        WireCodec.WriteGreeting(buffer, greeting);
        buffer.EndFrame(start);
        await stream.WriteAsync(buffer.Written, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the node's answer to the credentials.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The acceptance.</returns>
    /// <exception cref="AuthenticationException">The node refused the credentials.</exception>
    /// <exception cref="IOException">The node closed the link.</exception>
    private static async Task<Acceptance> ReadAnswerAsync(FrameReader reader, CancellationToken cancellationToken)
    {
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new IOException("The node closed the connection.");
        }

        return reader.Kind == MessageKind.Welcome
            ? WireCodec.ReadAcceptance(reader.Payload)
            : throw new AuthenticationException(ReadRefusal(reader));
    }

    /// <summary>Reads why the node refused.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The reason.</returns>
    private static string ReadRefusal(FrameReader reader) =>
        reader.Kind == MessageKind.Refused ? new WireReader(reader.Payload).ReadString() : "The node gave an unexpected answer.";
}
