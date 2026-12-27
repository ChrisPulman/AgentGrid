// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Knows the other hosts that the masters of this host have introduced.</summary>
/// <param name="store">The node's folder.</param>
internal sealed class GridDirectory(NodeStore store)
{
    /// <summary>Compares hosts with their addresses.</summary>
    private static readonly EqualityComparer<GridMember> _comparer = EqualityComparer<GridMember>.Create(IsSame);

    /// <summary>Guards the hosts.</summary>
    private readonly Lock _gate = new();

    /// <summary>The hosts by the master that introduced them.</summary>
    private readonly Dictionary<string, GridMember[]> _grids = store.LoadGrids();

    /// <summary>Gets what finds a host again when a router has given it another address, or <see langword="null"/>.</summary>
    public INodeSearch? Search { get; init; }

    /// <summary>Replaces the hosts of one master.</summary>
    /// <param name="master">The hash that identifies the master.</param>
    /// <param name="members">The hosts.</param>
    internal void Set(string master, GridMember[] members)
    {
        lock (_gate)
        {
            // Masters repeat the list with each connection.
            if (!_grids.TryGetValue(master, out var known) || !known.AsSpan().SequenceEqual(members, _comparer))
            {
                _grids[master] = members;
                store.SaveGrids(_grids);
            }
        }
    }

    /// <summary>Lists each host once, with the addresses that all masters know.</summary>
    /// <returns>The hosts.</returns>
    internal GridMember[] ListMembers()
    {
        lock (_gate)
        {
            var members = new Dictionary<Guid, GridMember>();
            foreach (var grid in _grids.Values)
            {
                foreach (var member in grid)
                {
                    // One of the masters may not have run for a long time, so its addresses are not the only ones.
                    members[member.HostId] = members.TryGetValue(member.HostId, out var other) && other.Fingerprint == member.Fingerprint
                        ? member with { Addresses = [.. new NodeEndpoint(member.Addresses, member.Port, member.Fingerprint, member.Token).With(other.Addresses).Hosts] }
                        : member;
                }
            }

            return [.. members.Values];
        }
    }

    /// <summary>Finds the master that introduced a host.</summary>
    /// <param name="hash">The hash of the secret the host shows.</param>
    /// <returns>The hash that identifies the master, or an empty string when nobody introduced the host.</returns>
    internal string FindMaster(string hash)
    {
        lock (_gate)
        {
            foreach (var (master, members) in _grids)
            {
                if (Array.Exists(members, member => Secrets.AreEqual(member.TrustHash, hash)))
                {
                    return master;
                }
            }

            return string.Empty;
        }
    }

    /// <summary>Checks whether a master has the same host in its grid that another master introduced.</summary>
    /// <param name="master">The hash that identifies the master.</param>
    /// <param name="hash">The hash of the secret the host shows.</param>
    /// <returns>Whether the master uses the host as well.</returns>
    internal bool IsShared(string master, string hash)
    {
        lock (_gate)
        {
            if (!_grids.TryGetValue(master, out var own))
            {
                return false;
            }

            foreach (var members in _grids.Values)
            {
                if (Array.Find(members, member => Secrets.AreEqual(member.TrustHash, hash)) is { } host)
                {
                    return Array.Exists(own, member => member.HostId == host.HostId && member.Fingerprint == host.Fingerprint);
                }
            }

            return false;
        }
    }

    /// <summary>Compares two hosts.</summary>
    /// <param name="left">The first host.</param>
    /// <param name="right">The second host.</param>
    /// <returns>Whether they are reached and recognized in the same way.</returns>
    private static bool IsSame(GridMember? left, GridMember? right) =>
        left is not null && right is not null && left with { Addresses = right.Addresses } == right && left.Addresses.AsSpan().SequenceEqual(right.Addresses);
}
