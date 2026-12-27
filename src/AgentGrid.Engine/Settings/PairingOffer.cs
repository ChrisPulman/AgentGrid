// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>Records a pairing code that has not been used yet.</summary>
/// <param name="CodeHash">The hash of the code.</param>
/// <param name="ExpiresAt">When the code stops working.</param>
internal sealed record PairingOffer(string CodeHash, DateTimeOffset ExpiresAt)
{
    /// <summary>Gets the hash of what a master presents that only knows the short code.</summary>
    public string ShortHash { get; init; } = string.Empty;

    /// <summary>Gets what proves to such a master that this node knows the code as well.</summary>
    public string Proof { get; init; } = string.Empty;
}
