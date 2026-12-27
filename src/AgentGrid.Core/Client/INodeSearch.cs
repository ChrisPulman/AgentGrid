// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Looks for hosts in the local network.</summary>
internal interface INodeSearch
{
    /// <summary>Lists the hosts that answer.</summary>
    /// <param name="port">Their port.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The hosts, also the one of this computer.</returns>
    Task<Neighbor[]> ListAsync(int port, CancellationToken cancellationToken);

    /// <summary>Looks for a host whose address has changed. That only happens in a network in which it was before.</summary>
    /// <param name="endpoint">The host with the addresses it had.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Its new address, or an empty string.</returns>
    Task<string> FindAsync(NodeEndpoint endpoint, CancellationToken cancellationToken);
}
