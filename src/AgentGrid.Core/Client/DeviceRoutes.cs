// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;

namespace AgentGrid.Core.Client;

/// <summary>Gives known private routes a head start without dropping DNS or public addresses.</summary>
internal static class DeviceRoutes
{
    /// <summary>Private LAN and shared address space, including tailnet IPv4 routes.</summary>
    private static readonly IPNetwork[] Networks =
    [
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("fc00::/7"),
    ];

    /// <summary>Preserves order within each route class.</summary>
    /// <param name="hosts">Candidate node addresses.</param>
    /// <returns>Private routes followed by the remaining addresses.</returns>
    internal static string[] Order(string[] hosts)
    {
        if (hosts.Length <= 1)
        {
            return hosts;
        }

        List<string> first = [];
        List<string> rest = [];
        foreach (var host in hosts)
        {
            var local = IPAddress.TryParse(host, out var address) && IsPrivate(address);
            (local ? first : rest).Add(host);
        }

        return [.. first, .. rest];
    }

    /// <summary>Checks the address against the private network list.</summary>
    /// <param name="address">A literal address.</param>
    /// <returns>Whether this is loopback or a known private range.</returns>
    internal static bool IsPrivate(IPAddress address) =>
        IPAddress.IsLoopback(address) || Array.Exists(Networks, network => network.Contains(address));
}
