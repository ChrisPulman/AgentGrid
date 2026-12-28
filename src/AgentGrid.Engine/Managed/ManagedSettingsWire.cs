// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.Managed;

/// <summary>Serves one read-only effective-settings inspection for a paired Master.</summary>
internal static class ManagedSettingsWire
{
    /// <summary>Reads a bounded request and rechecks current pairing before inspecting settings.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated Master identity.</param>
    /// <param name="stream">Dedicated secure stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>Completion of the one-shot inspection.</returns>
    internal static async Task RunAsync(string node, string hash, Stream stream, CancellationTokenSource ending)
    {
        ending.CancelAfter(ManagedSettingsClient.Deadline);
        var token = ending.Token;
        ManagedReport reply;
        try
        {
            var json = await McpPipeFrame.ReadAsync(stream, ManagedSettingsClient.MaximumBytes, token).ConfigureAwait(false);
            var request = JsonSerializer.Deserialize(json, ManagedSettingsJsonContext.Default.ManagedSettingsRequest);
            reply = request is null || !PreviewGrants.IsPaired(node, hash)
                ? new(false, "Managed-settings access denied.", [], [])
                : await new ManagedPolicy(node).InspectAsync(request.Project, request.Folder, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NotSupportedException || McpPipeFrame.IsTransport(error))
        {
            reply = new(false, "Managed-settings request failed.", [], []);
        }

        var response = JsonSerializer.Serialize(reply, ManagedSettingsJsonContext.Default.ManagedReport);
        await McpPipeFrame.WriteAsync(stream, response, ManagedSettingsClient.MaximumBytes, token).ConfigureAwait(false);
    }
}
