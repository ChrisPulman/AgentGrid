// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using AgentGrid.Core.Client;

namespace AgentGrid.Engine.Network;

/// <summary>Asks the computers in the local network whether a node answers on them. That needs no other port in their firewalls than the one that masters use anyway.</summary>
/// <param name="listRanges">Lists the networks of this computer.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class LocalNetwork(Func<List<LocalRange>> listRanges, TimeProvider timeProvider) : INodeSearch
{
    /// <summary>The most computers to ask at the same time.</summary>
    private const int MaxOpen = 128;

    /// <summary>How long an answer is good enough for the next one who looks for a host.</summary>
    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(20);

    /// <summary>The last searches. Several hosts that are away at the same time are found by one of them.</summary>
    private readonly Dictionary<(LocalRange Range, int Port), (Task<Neighbor[]> Work, long StartedAt)> _searches = [];

    /// <summary>Guards the searches.</summary>
    private readonly Lock _gate = new();

    /// <summary>Gets the search that everything in this program shares.</summary>
    public static LocalNetwork Shared { get; } = new(ListRanges, TimeProvider.System);

    /// <inheritdoc/>
    public async Task<Neighbor[]> ListAsync(int port, CancellationToken cancellationToken)
    {
        // Two network adapters are often in the same network.
        List<Neighbor> all = [];
        foreach (var found in await Task.WhenAll(listRanges().ConvertAll(range => SearchAsync(range, port, TimeSpan.Zero))).WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            foreach (var neighbor in found)
            {
                if (!all.Exists(known => known.Address == neighbor.Address))
                {
                    all.Add(neighbor);
                }
            }
        }

        return [.. all];
    }

    /// <inheritdoc/>
    public async Task<string> FindAsync(NodeEndpoint endpoint, CancellationToken cancellationToken)
    {
        foreach (var range in listRanges())
        {
            // Nobody asks around in the network of a café because a computer at home is off.
            if (!Array.Exists(endpoint.Hosts, host => IPAddress.TryParse(host, out var address) && range.Contains(address)))
            {
                continue;
            }

            var found = await SearchAsync(range, endpoint.Port, Freshness).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (Array.Find(found, neighbor => neighbor.Fingerprint == endpoint.Fingerprint) is { } host)
            {
                return host.Address;
            }
        }

        return string.Empty;
    }

    /// <summary>Lists the local networks of this computer. A network without a way out only leads to virtual machines.</summary>
    /// <returns>The networks.</returns>
    internal static List<LocalRange> ListRanges()
    {
        List<LocalRange> ranges = [];
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up || network.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            {
                continue;
            }

            var properties = network.GetIPProperties();
            foreach (var item in properties.UnicastAddresses)
            {
                if (properties.GatewayAddresses.Count > 0 && LocalRange.Create(item.Address, item.PrefixLength) is { } range && range.IsLocal())
                {
                    ranges.Add(range);
                }
            }
        }

        return ranges;
    }

    /// <summary>Asks everybody in a network.</summary>
    /// <param name="range">The network.</param>
    /// <param name="port">The port.</param>
    /// <returns>The hosts that have answered.</returns>
    private static async Task<Neighbor[]> AskAsync(LocalRange range, int port)
    {
        ConcurrentBag<Neighbor> found = [];
        await Parallel.ForEachAsync(range.ListAddresses(), new ParallelOptions { MaxDegreeOfParallelism = MaxOpen }, async (address, cancellationToken) =>
        {
            if (await NodeProbe.AskAsync(address, port, cancellationToken).ConfigureAwait(false) is { } neighbor)
            {
                found.Add(neighbor);
            }
        }).ConfigureAwait(false);
        return [.. found];
    }

    /// <summary>Searches a network, unless that is going on or was just done.</summary>
    /// <param name="range">The network.</param>
    /// <param name="port">The port.</param>
    /// <param name="age">How old an answer may be.</param>
    /// <returns>The hosts.</returns>
    private Task<Neighbor[]> SearchAsync(LocalRange range, int port, TimeSpan age)
    {
        Task<Neighbor[]> work;
        lock (_gate)
        {
            if (_searches.TryGetValue((range, port), out var last) && (!last.Work.IsCompleted || timeProvider.GetElapsedTime(last.StartedAt) < age))
            {
                work = last.Work;
            }
            else
            {
                work = Task.Run(() => AskAsync(range, port));
                _searches[(range, port)] = (work, timeProvider.GetTimestamp());
            }
        }

        return work;
    }
}
