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
    /// <summary>Gets the isolated remote profile approved for this route.</summary>
    public Guid RemoteProfile { get; init; }

    /// <summary>Gets the loopback port of an optional authenticated relay.</summary>
    public int RelayPort { get; init; }

    /// <summary>Gets the selected SSH alias or distribution.</summary>
    public string RemoteName { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the route uses WSL localhost forwarding.</summary>
    public bool RemoteWsl { get; init; }

    /// <summary>Gets a value indicating whether the user supplied the remote program.</summary>
    public bool RemoteStaged { get; init; }

    /// <summary>Gets the addresses the host last had. They help to find it again when the first one has changed.</summary>
    public string[] Addresses { get; init; } = [];

    /// <summary>Gets the address that worked last, or an empty string. The one of the pairing stays, because it may be the only one that works from elsewhere.</summary>
    public string LastAddress { get; init; } = string.Empty;

    /// <summary>Gets the address that the user wants to be tried first, such as the one of Tailscale, or an empty string.</summary>
    public string Preferred { get; init; } = string.Empty;

    /// <summary>Gets the session of an agent in whose cloud environment the host runs, or an empty string.</summary>
    public string Cloud { get; init; } = string.Empty;

    /// <summary>Gets the address that worked last, or else the one of the pairing.</summary>
    private string Usual => LastAddress.Length > 0 ? LastAddress : Address;

    /// <summary>Describes how to reach the host.</summary>
    /// <returns>The endpoint. The address that the user wants or that worked last is tried first.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal NodeEndpoint ToEndpoint() =>
        RemoteProfile != Guid.Empty
            ? new(["127.0.0.1"], Port, Fingerprint, Token) { Forwarded = true }
            : new NodeEndpoint([Preferred.Length > 0 ? Preferred : Usual], Port, Fingerprint, Token)
            { RelayPort = RelayPort, KeepOrder = Preferred.Length > 0 }.With([Usual, Address, .. Addresses]);
}
