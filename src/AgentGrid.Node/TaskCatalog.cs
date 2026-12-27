// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Discovers explicit installation identifiers through the authenticated catalog.</summary>
internal static class TaskCatalog
{
    /// <summary>Reads the host catalog without starting work.</summary>
    /// <param name="endpoint">The paired host.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops discovery.</param>
    /// <returns>Zero when the catalog arrived.</returns>
    /// <exception cref="IOException">The host closed before reporting its catalog.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, TextWriter output, CancellationToken cancellationToken)
    {
        await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        while (await link.Reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (link.Reader.Kind != MessageKind.Catalog)
            {
                continue;
            }

            var entries = Array.ConvertAll(WireCodec.ReadCatalog(link.Reader.Payload), static agent => new TaskCatalogEntry(agent.Id, agent.Name, agent.IsUsable));
            var json = JsonSerializer.Serialize(entries, TaskJsonContext.Default.TaskCatalogEntryArray);
            await output.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
            return 0;
        }

        throw new IOException("Host closed before reporting its catalog.");
    }
}
