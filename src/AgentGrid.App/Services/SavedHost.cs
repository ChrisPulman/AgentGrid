// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;

namespace AgentGrid.App.Services;

/// <summary>Remembers a paired host.</summary>
/// <param name="Id">The host.</param>
/// <param name="Name">The host's name.</param>
/// <param name="Address">The address the host was paired with.</param>
/// <param name="Port">The port.</param>
/// <param name="Fingerprint">The certificate the host must present.</param>
/// <param name="Token">This master's secret for the host.</param>
internal sealed record SavedHost(
    Guid Id,
    string Name,
    string Address,
    int Port,
    string Fingerprint,
    string Token)
{
    /// <summary>Gets the addresses the host last had. They help to find it again when the first one has changed.</summary>
    public string[] Addresses { get; init; } = [];

    /// <summary>Describes how to reach the host.</summary>
    /// <returns>The endpoint.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NodeEndpoint ToEndpoint() => new NodeEndpoint([Address], Port, Fingerprint, Token).With(Addresses);
}
