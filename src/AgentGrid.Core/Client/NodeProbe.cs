// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Finds out whether a node answers at an address. It learns what the node tells everybody, and tells nothing.</summary>
internal static class NodeProbe
{
    /// <summary>What the certificate of every node is made out to.</summary>
    internal const string Subject = "CN=AgentGrid Node";

    /// <summary>How long a computer in the same network may take to accept a connection.</summary>
    private static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(1);

    /// <summary>How long a node may take to say who it is.</summary>
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(4);

    /// <summary>Asks a computer.</summary>
    /// <param name="address">Its address.</param>
    /// <param name="port">The port.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The node, or <see langword="null"/> when there is none.</returns>
    internal static async Task<Neighbor?> AskAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ConnectTime);
        using var client = new TcpClient(address.AddressFamily) { NoDelay = true };
        var found = new Neighbor(address.ToString(), port, string.Empty, string.Empty, string.Empty);
        try
        {
            await client.ConnectAsync(address, port, deadline.Token).ConfigureAwait(false);
            deadline.CancelAfter(AnswerTime);
            await using var stream = new SslStream(client.GetStream());
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = "agentgrid",
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                {
                    // Whoever pairs with the node or uses it checks the fingerprint.
                    found = certificate?.Subject == Subject ? found with { Fingerprint = CertificatePin.GetFingerprint(certificate) } : found;
                    return found.Fingerprint.Length > 0;
                },
            };
            await stream.AuthenticateAsClientAsync(options, deadline.Token).ConfigureAwait(false);
            await Handshake.SendAsync(stream, MessageKind.Who, 0, static (_, _) => { }, deadline.Token).ConfigureAwait(false);
            var (kind, payload) = await Handshake.ReadAsync(stream, deadline.Token).ConfigureAwait(false);
            return kind == MessageKind.About ? Read(found, payload) : found;
        }
        catch (Exception exception) when (IsExpected(exception) && !cancellationToken.IsCancellationRequested)
        {
            // An older node closes the connection when it is asked for its name.
            return found.Fingerprint.Length > 0 ? found : null;
        }
    }

    /// <summary>Checks whether a problem only means that no node is there, or an older one.</summary>
    /// <param name="exception">The problem.</param>
    /// <returns>Whether it does.</returns>
    private static bool IsExpected(Exception exception) =>
        exception is IOException or SocketException or AuthenticationException or InvalidDataException or OperationCanceledException;

    /// <summary>Reads what a node says about itself.</summary>
    /// <param name="found">The node.</param>
    /// <param name="payload">What it says.</param>
    /// <returns>The node with its name.</returns>
    private static Neighbor Read(Neighbor found, byte[] payload)
    {
        var reader = new WireReader(payload);
        return found with { Name = reader.ReadString(), Platform = reader.ReadString() };
    }
}
