// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Names the kinds of networks for which Windows Firewall has rules. The numbers are those of Windows.</summary>
[Flags]
internal enum FirewallNetworks
{
    /// <summary>No network.</summary>
    None = 0,

    /// <summary>The network of a company.</summary>
    Domain = 1 << 0,

    /// <summary>A network at home or at work that the user trusts.</summary>
    Private = 1 << 1,

    /// <summary>Every other network.</summary>
    Public = 1 << 2,
}
