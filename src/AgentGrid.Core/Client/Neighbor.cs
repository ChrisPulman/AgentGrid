// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Is a host that was found in the local network. Nothing proves yet who it is.</summary>
/// <param name="Address">Its address.</param>
/// <param name="Port">Its port.</param>
/// <param name="Fingerprint">The fingerprint of the certificate it presented.</param>
/// <param name="Name">What it is called, or an empty string when its version does not say so.</param>
/// <param name="Platform">Its operating system and architecture, or an empty string.</param>
internal sealed record Neighbor(string Address, int Port, string Fingerprint, string Name, string Platform)
{
    /// <summary>Gets a value indicating whether the host understands short pairing codes. Those that do also say what they are called.</summary>
    public bool TakesShortCodes => Name.Length > 0;
}
