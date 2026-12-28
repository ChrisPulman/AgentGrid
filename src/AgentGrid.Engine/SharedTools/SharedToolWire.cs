// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Serves one registry operation for an authenticated Master.</summary>
internal static class SharedToolWire
{
    /// <summary>Reads a bounded operation and delegates authorization to the registry.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated Master identity.</param>
    /// <param name="stream">Dedicated secure stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>Completion of the one-shot exchange.</returns>
    internal static async Task RunAsync(string node, string hash, Stream stream, CancellationTokenSource ending)
    {
        ending.CancelAfter(SharedToolClient.Deadline);
        var token = ending.Token;
        SharedToolReply reply;
        try
        {
            var json = await McpPipeFrame.ReadAsync(stream, SharedToolClient.MaximumBytes, token).ConfigureAwait(false);
            var request = JsonSerializer.Deserialize(json, SharedToolJsonContext.Default.SharedToolRequest);
            reply = request is null
                ? new(false, "Invalid shared-tool request.", [])
                : await new SharedToolManager(node).ExecuteAsync(hash, request, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or ArgumentException || McpPipeFrame.IsTransport(error))
        {
            reply = new(false, "Shared-tool request failed.", []);
        }

        var response = JsonSerializer.Serialize(reply, SharedToolJsonContext.Default.SharedToolReply);
        await McpPipeFrame.WriteAsync(stream, response, SharedToolClient.MaximumBytes, token).ConfigureAwait(false);
    }
}
