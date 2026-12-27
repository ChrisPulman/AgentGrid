// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Core.Wire;

/// <summary>Tells a master that its credentials were accepted.</summary>
/// <param name="Node">The node's identity.</param>
/// <param name="Token">The token issued by pairing, or an empty string.</param>
/// <param name="Protocol">The protocol version the node speaks. When it is lower than the master's, the link only serves to update the node.</param>
internal sealed record Acceptance(NodeIdentity Node, string Token, int Protocol)
{
    /// <summary>Gets what proves that the node knows the short code it was paired with, or an empty string.</summary>
    public string Proof { get; init; } = string.Empty;
}
