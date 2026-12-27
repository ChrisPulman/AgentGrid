// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Identifies a host independently of the address used to reach it.</summary>
/// <param name="Id">The identifier that never changes.</param>
/// <param name="Name">The display name.</param>
/// <param name="Platform">The operating system and architecture.</param>
/// <param name="Version">The AgentGrid version.</param>
/// <param name="Addresses">Where other machines can reach the host. Empty when it only accepts its own machine.</param>
internal sealed record NodeIdentity(
    Guid Id,
    string Name,
    string Platform,
    string Version,
    string[] Addresses)
{
    /// <summary>Gets the session of an agent in whose cloud environment the node runs, or an empty string for a computer of the user.</summary>
    public string Cloud { get; init; } = string.Empty;
}
