// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;

namespace AgentGrid.Tests.Fakes;

/// <summary>Knows who is in the local network without asking anybody there.</summary>
internal sealed class FakeSearch : INodeSearch
{
    /// <summary>Gets the computers in the network.</summary>
    public List<Neighbor> Neighbors { get; } = [];

    /// <summary>Gets how often a lost computer was looked for.</summary>
    public int Searches { get; private set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<Neighbor[]> ListAsync(int port, CancellationToken cancellationToken) => Task.FromResult(Neighbors.ToArray());

    /// <inheritdoc/>
    public Task<string> FindAsync(NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        Searches++;
        return Task.FromResult(Neighbors.Find(neighbor => neighbor.Fingerprint == endpoint.Fingerprint)?.Address ?? string.Empty);
    }
}
