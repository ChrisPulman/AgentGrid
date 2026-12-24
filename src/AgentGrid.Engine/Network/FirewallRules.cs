// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;

namespace AgentGrid.Engine.Network;

/// <summary>Finds out what several rules of Windows Firewall mean together.</summary>
internal static class FirewallRules
{
    /// <summary>Gets the kinds of networks.</summary>
    public static ImmutableArray<FirewallNetworks> All { get; } = [FirewallNetworks.Domain, FirewallNetworks.Private, FirewallNetworks.Public];

    /// <summary>Leaves out the networks that do not matter. Tailscale tells Windows that its own network is private, so a public Wi-Fi next to it says nothing about it.</summary>
    /// <param name="networks">The networks.</param>
    /// <param name="isPrivate">Whether only the network of Tailscale matters.</param>
    /// <returns>The networks that matter.</returns>
    internal static FirewallNetworks FindRelevant(FirewallNetworks networks, bool isPrivate) =>
        isPrivate && (networks & ~FirewallNetworks.Public) != FirewallNetworks.None ? networks & ~FirewallNetworks.Public : networks;

    /// <summary>Checks which networks a program cannot be called from.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="program">The program.</param>
    /// <param name="guarded">The networks in which the firewall is on.</param>
    /// <param name="isPrivate">Whether only the network of Tailscale matters.</param>
    /// <returns>The networks.</returns>
    internal static FirewallNetworks FindClosed(List<FirewallRule> rules, string program, FirewallNetworks guarded, bool isPrivate)
    {
        var closed = FirewallNetworks.None;
        foreach (var network in All)
        {
            if ((guarded & network) == network && (rules.Exists(rule => rule.Blocks(program, network)) || !rules.Exists(rule => rule.Allows(program, network, isPrivate))))
            {
                closed |= network;
            }
        }

        return closed;
    }
}
