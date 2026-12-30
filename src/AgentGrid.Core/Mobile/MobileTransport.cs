// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Authentication;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;

namespace AgentGrid.Core.Mobile;

/// <summary>Uses a mobile-only capability over certificate-pinned TLS.</summary>
internal static class MobileTransport
{
    /// <summary>Wire rejection for an expired or revoked credential.</summary>
    internal const string Revoked = "Device access revoked.";

    /// <summary>Maximum time spent connecting and awaiting a response.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(25);

    /// <summary>Exchanges a single-use ticket for a device-specific credential.</summary>
    /// <param name="ticket">Full mobile pairing line.</param>
    /// <param name="deviceName">Name visible to the owner.</param>
    /// <param name="token">User cancellation.</param>
    /// <returns>Durable registration.</returns>
    /// <exception cref="ArgumentException">The ticket is invalid.</exception>
    /// <exception cref="AuthenticationException">Pairing was refused.</exception>
    internal static async Task<MobileEndpoint> PairAsync(string ticket, string deviceName, CancellationToken token)
    {
        if (!PairingTicket.TryParse(ticket, out var code) || !IsPrivate(code.Host) || code.Port is < 1 or > IPEndPoint.MaxPort || code.Hosts.Length != 1)
        {
            throw new ArgumentException("Paste the full private pairing code from Mobile devices.", nameof(ticket));
        }

        var endpoint = new MobileEndpoint(code.Host, code.Port, code.Fingerprint, code.Code, string.Empty);
        var reply = await SendAsync(endpoint, new("pair") { Text = deviceName }, token).ConfigureAwait(false);
        if (reply.Error.Length != 0 || string.IsNullOrEmpty(reply.DeviceId) || string.IsNullOrEmpty(reply.Text))
        {
            throw new AuthenticationException("Pairing failed. Request a new code on the Master.");
        }

        return endpoint with { Token = reply.Text, DeviceId = reply.DeviceId };
    }

    /// <summary>Allows only literal private IPv4 and loopback endpoints.</summary>
    /// <param name="host">Advertised address.</param>
    /// <returns>Whether mobile access can bind to this address.</returns>
    internal static bool IsPrivate(string host) =>
        IPAddress.TryParse(host, out var address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && DeviceRoutes.IsPrivate(address);

    /// <summary>Sends a request only after verifying the paired Master.</summary>
    /// <param name="endpoint">Stored identity.</param>
    /// <param name="request">Selected operation.</param>
    /// <param name="token">User cancellation.</param>
    /// <returns>Server reply.</returns>
    /// <exception cref="AuthenticationException">The Master revoked access.</exception>
    /// <exception cref="IOException">The request timed out.</exception>
    internal static async Task<MobileReply> SendAsync(MobileEndpoint endpoint, MobileRequest request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Deadline);
        try
        {
            var route = new NodeEndpoint([endpoint.Host], endpoint.Port, endpoint.Fingerprint, endpoint.Token);
            await using var link = await ConnectMasterAsync(route, timeout.Token).ConfigureAwait(false);
            var envelope = new MobileEnvelope(endpoint.Token, request);
            await MobileFrames.WriteAsync(link.Stream, envelope, MobileJson.Default.MobileEnvelope, MobileFrames.RequestLimit, timeout.Token).ConfigureAwait(false);
            var reply = await MobileFrames.ReadAsync(link.Stream, MobileJson.Default.MobileReply, MobileFrames.ReplyLimit, timeout.Token).ConfigureAwait(false);
            return reply.Error == Revoked ? throw new AuthenticationException(Revoked) : reply;
        }
        catch (OperationCanceledException exception) when (!token.IsCancellationRequested)
        {
            throw new IOException("The Master did not respond in time. Check Mobile devices and your Tailscale or Wi-Fi connection.", exception);
        }
    }

    /// <summary>Explains mobile listener failures independently of node sharing settings.</summary>
    /// <param name="route">Pinned private address from the ticket or saved registration.</param>
    /// <param name="token">Connection deadline.</param>
    /// <returns>The authenticated channel.</returns>
    /// <exception cref="IOException">The mobile listener is unreachable or its identity changed.</exception>
    private static async Task<SecureChannel> ConnectMasterAsync(NodeEndpoint route, CancellationToken token)
    {
        try
        {
            return await HostFinder.FindAsync(route, token).ConfigureAwait(false);
        }
        catch (IOException error) when (error.InnerException is AuthenticationException)
        {
            throw new IOException("The Master identity could not be verified. Check the desktop and create a new ticket in Mobile devices.", error);
        }
        catch (IOException error)
        {
            throw new IOException(
                $"Cannot reach the Master at {route.Hosts[0]}:{route.Port}. Check Mobile devices and the Tailscale or Wi-Fi connection on both devices.",
                error);
        }
    }
}
