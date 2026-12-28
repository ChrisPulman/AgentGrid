// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Reads effective managed settings over a dedicated paired connection.</summary>
internal static class ManagedSettingsClient
{
    /// <summary>Maximum encoded request or reply size.</summary>
    internal const int MaximumBytes = 512 * 1024;

    /// <summary>Maximum lifetime of one inspection.</summary>
    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);

    /// <summary>Authenticates and reads the selected project's effective settings.</summary>
    /// <param name="endpoint">Paired node endpoint.</param>
    /// <param name="project">Project identity.</param>
    /// <param name="folder">Selected workspace.</param>
    /// <param name="token">Caller lifetime.</param>
    /// <returns>The bounded effective settings report.</returns>
    /// <exception cref="IOException">Authentication or transport fails.</exception>
    /// <exception cref="InvalidDataException">The reply is malformed.</exception>
    internal static async Task<ManagedReport> ReadAsync(NodeEndpoint endpoint, Guid project, string folder, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(Deadline);
        await using var channel = await HostFinder.FindAsync(endpoint, deadline.Token).ConfigureAwait(false);
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
        await Handshake.SendAsync(channel.Stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, deadline.Token).ConfigureAwait(false);
        if ((await Handshake.ReadAsync(channel.Stream, deadline.Token).ConfigureAwait(false)).Kind != MessageKind.Welcome)
        {
            throw new IOException("The node declined managed-settings access.");
        }

        await Handshake.SendAsync(channel.Stream, MessageKind.ManagedSettingsRequest, false, static (_, _) => { }, deadline.Token).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(new(project, folder), ManagedSettingsJsonContext.Default.ManagedSettingsRequest);
        await McpPipeFrame.WriteAsync(channel.Stream, json, MaximumBytes, deadline.Token).ConfigureAwait(false);
        var reply = await McpPipeFrame.ReadAsync(channel.Stream, MaximumBytes, deadline.Token).ConfigureAwait(false);
        try
        {
            var report = JsonSerializer.Deserialize(reply, ManagedSettingsJsonContext.Default.ManagedReport);
            return report is { Status: not null, Settings: not null, Sources: not null }
                ? report
                : throw new InvalidDataException("Invalid managed-settings reply.");
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid managed-settings reply.");
        }
    }
}
