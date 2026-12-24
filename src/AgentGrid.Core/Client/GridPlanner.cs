// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Core.Client;

/// <summary>Introduces the hosts of a master to each other, so that orchestrators reach nodes without the master.</summary>
internal static class GridPlanner
{
    /// <summary>Lists the other hosts for one host.</summary>
    /// <param name="target">The host that gets the list.</param>
    /// <param name="hosts">All hosts.</param>
    /// <param name="seed">The master's secret. Each pair of hosts gets its own secrets from it.</param>
    /// <returns>The other hosts.</returns>
    internal static GridMember[] CreateFor(Guid target, IReadOnlyList<GridHost> hosts, string seed)
    {
        var members = new List<GridMember>(hosts.Count);
        foreach (var host in hosts)
        {
            if (host.HostId == target)
            {
                continue;
            }

            members.Add(new(
                host.HostId,
                host.Name,
                host.Addresses,
                host.Port,
                host.Fingerprint,
                CreateToken(seed, target, host.HostId),
                Secrets.Hash(CreateToken(seed, host.HostId, target))));
        }

        return [.. members];
    }

    /// <summary>Derives the secret one host shows to another.</summary>
    /// <param name="seed">The master's secret.</param>
    /// <param name="caller">The host that connects.</param>
    /// <param name="called">The host that is connected to.</param>
    /// <returns>The secret.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string CreateToken(string seed, Guid caller, Guid called) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(seed), Encoding.UTF8.GetBytes($"{caller:N}>{called:N}")));
}
