// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Invokes one reviewed tool over a dedicated paired connection.</summary>
internal static class ReplyToolClient
{
    /// <summary>Maximum encoded request and reply size.</summary>
    internal const int MaximumBytes = 128 * 1024;

    /// <summary>Maximum invocation lifetime.</summary>
    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);

    /// <summary>Authenticates to the selected node and invokes a configured tool.</summary>
    /// <param name="endpoint">Selected paired node.</param>
    /// <param name="project">Saved project.</param>
    /// <param name="folder">Selected checkout.</param>
    /// <param name="server">Configured server name.</param>
    /// <param name="request">Reviewed tools/call JSON.</param>
    /// <param name="token">Caller lifetime.</param>
    /// <returns>The complete JSON-RPC response.</returns>
    /// <exception cref="IOException">Authentication or transport fails.</exception>
    internal static async Task<string> CallAsync(NodeEndpoint endpoint, Guid project, string folder, string server, string request, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Deadline);
        await using var channel = await HostFinder.FindAsync(endpoint, deadline.Token).ConfigureAwait(false);
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
        await Handshake.SendAsync(channel.Stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, deadline.Token).ConfigureAwait(false);
        if ((await Handshake.ReadAsync(channel.Stream, deadline.Token).ConfigureAwait(false)).Kind != MessageKind.Welcome)
        {
            throw new IOException("The node declined tool access.");
        }

        await Handshake.SendAsync(channel.Stream, MessageKind.ReplyToolRequest, false, static (_, _) => { }, deadline.Token).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(new(project, folder, server, request), ReplyToolJsonContext.Default.ReplyToolRequest);
        await McpPipeFrame.WriteAsync(channel.Stream, json, MaximumBytes, deadline.Token).ConfigureAwait(false);
        return await McpPipeFrame.ReadAsync(channel.Stream, MaximumBytes, deadline.Token).ConfigureAwait(false);
    }
}
