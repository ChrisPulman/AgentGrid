// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Opens a dedicated pinned TLS connection for each approved service stream.</summary>
internal static class PreviewClient
{
    /// <summary>Lists approved listeners.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="folder">Workspace on that node.</param>
    /// <param name="token">Cancels discovery.</param>
    /// <returns>Available ports.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static Task<int[]> ListAsync(NodeEndpoint endpoint, string folder, CancellationToken token) =>
        RequestAsync(endpoint, folder, 0, null, token);

    /// <summary>Forwards a single local connection.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="folder">Workspace on that node.</param>
    /// <param name="port">Selected listener.</param>
    /// <param name="local">Local browser stream.</param>
    /// <param name="token">Stops forwarding.</param>
    /// <returns>Completion of the stream.</returns>
    internal static Task ForwardAsync(NodeEndpoint endpoint, string folder, int port, Stream local, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        return RequestAsync(endpoint, folder, port, local, token);
    }

    /// <summary>Stops both directions when either peer disconnects.</summary>
    /// <param name="first">Local connection.</param>
    /// <param name="second">Secure channel.</param>
    /// <param name="token">Revocation or shutdown.</param>
    /// <returns>Completion of both copies.</returns>
    internal static async Task RelayAsync(Stream first, Stream second, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var send = first.CopyToAsync(second, stop.Token);
        var receive = second.CopyToAsync(first, stop.Token);
        _ = await Task.WhenAny(send, receive).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await Task.WhenAll(send, receive).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            // The opposite direction finished first.
        }
    }

    /// <summary>Authenticates before transmitting any workspace details.</summary>
    /// <param name="endpoint">Pinned endpoint.</param>
    /// <param name="folder">Exact workspace.</param>
    /// <param name="port">Requested port or zero for discovery.</param>
    /// <param name="local">Optional browser stream.</param>
    /// <param name="token">Stops the connection.</param>
    /// <returns>Approved ports on discovery.</returns>
    /// <exception cref="IOException">The node declined the connection.</exception>
    private static async Task<int[]> RequestAsync(NodeEndpoint endpoint, string folder, int port, Stream? local, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int setupSeconds = 10;
        deadline.CancelAfter(TimeSpan.FromSeconds(setupSeconds));
        var setup = deadline.Token;
        await using var channel = await HostFinder.FindAsync(endpoint, setup).ConfigureAwait(false);
        var stream = channel.Stream;
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
        await Handshake.SendAsync(stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, setup).ConfigureAwait(false);
        if ((await Handshake.ReadAsync(stream, setup).ConfigureAwait(false)).Kind != MessageKind.Welcome)
        {
            throw new IOException("The node declined workspace access.");
        }

        await Handshake.SendAsync(
            stream,
            MessageKind.PreviewRequest,
            (folder, port),
            static (buffer, request) =>
            {
                buffer.WriteString(request.folder);
                buffer.WriteCount(request.port);
            },
            setup).ConfigureAwait(false);
        var answer = await Handshake.ReadAsync(stream, setup).ConfigureAwait(false);
        if (answer.Kind != MessageKind.PreviewReady)
        {
            throw new IOException("The requested service is unavailable.");
        }

        if (local is null)
        {
            return Decode(answer.Payload);
        }

        deadline.CancelAfter(Timeout.InfiniteTimeSpan);
        await RelayAsync(local, stream, token).ConfigureAwait(false);
        return [];
    }

    /// <summary>Checks the port list before showing it.</summary>
    /// <param name="payload">Node response.</param>
    /// <returns>Validated ports.</returns>
    /// <exception cref="InvalidDataException">A port was invalid.</exception>
    private static int[] Decode(byte[] payload)
    {
        var reader = new WireReader(payload);
        var count = reader.ReadCount();
        if (count > IPEndPoint.MaxPort)
        {
            throw new InvalidDataException("Too many service ports.");
        }

        var ports = new int[count];
        for (var index = 0; index < count; ++index)
        {
            ports[index] = reader.ReadNumber();
            if (ports[index] is < 1 or > IPEndPoint.MaxPort)
            {
                throw new InvalidDataException("Invalid service port.");
            }
        }

        return ports;
    }
}
