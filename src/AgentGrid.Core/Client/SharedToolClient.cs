// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Exchanges one registry operation over a dedicated pinned connection.</summary>
internal static class SharedToolClient
{
    /// <summary>Maximum encoded request or reply size.</summary>
    internal const int MaximumBytes = 512 * 1024;

    /// <summary>Maximum lifetime of one registry exchange.</summary>
    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);

    /// <summary>Authenticates before sending one shared-tool operation.</summary>
    /// <param name="endpoint">Paired node endpoint.</param>
    /// <param name="request">Registry operation.</param>
    /// <param name="token">Caller lifetime.</param>
    /// <returns>The node's bounded registry response.</returns>
    /// <exception cref="IOException">Authentication or transport fails.</exception>
    /// <exception cref="InvalidDataException">The reply is malformed.</exception>
    internal static async Task<SharedToolReply> SendAsync(NodeEndpoint endpoint, SharedToolRequest request, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Deadline);
        await using var channel = await HostFinder.FindAsync(endpoint, deadline.Token).ConfigureAwait(false);
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
        await Handshake.SendAsync(channel.Stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, deadline.Token).ConfigureAwait(false);
        if ((await Handshake.ReadAsync(channel.Stream, deadline.Token).ConfigureAwait(false)).Kind != MessageKind.Welcome)
        {
            throw new IOException("The node declined shared-tool access.");
        }

        await Handshake.SendAsync(channel.Stream, MessageKind.SharedToolRequest, false, static (_, _) => { }, deadline.Token).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(request, SharedToolJsonContext.Default.SharedToolRequest);
        await McpPipeFrame.WriteAsync(channel.Stream, json, MaximumBytes, deadline.Token).ConfigureAwait(false);
        var reply = await McpPipeFrame.ReadAsync(channel.Stream, MaximumBytes, deadline.Token).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize(reply, SharedToolJsonContext.Default.SharedToolReply) ?? throw new InvalidDataException("Invalid shared-tool reply.");
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid shared-tool reply.");
        }
    }
}
