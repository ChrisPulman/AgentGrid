// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Knows the other hosts that the masters of this host have introduced.</summary>
/// <param name="store">The node's folder.</param>
internal sealed class GridDirectory(NodeStore store)
{
    /// <summary>Guards the hosts.</summary>
    private readonly Lock _gate = new();

    /// <summary>The hosts by the master that introduced them.</summary>
    private readonly Dictionary<string, GridMember[]> _grids = store.LoadGrids();

    /// <summary>Replaces the hosts of one master.</summary>
    /// <param name="master">The hash that identifies the master.</param>
    /// <param name="members">The hosts.</param>
    internal void Set(string master, GridMember[] members)
    {
        lock (_gate)
        {
            // A host that did not change keeps its instance, so that open links stay open.
            var known = _grids.GetValueOrDefault(master) ?? [];
            _grids[master] = Array.ConvertAll(members, member => Array.Find(known, item => IsSame(item, member)) ?? member);
            store.SaveGrids(_grids);
        }
    }

    /// <summary>Lists each host once.</summary>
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
                    members[member.HostId] = member;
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

    /// <summary>Compares two hosts.</summary>
    /// <param name="left">The first host.</param>
    /// <param name="right">The second host.</param>
    /// <returns>Whether they are reached and recognized in the same way.</returns>
    private static bool IsSame(GridMember left, GridMember right) =>
        left with { Addresses = right.Addresses } == right && left.Addresses.AsSpan().SequenceEqual(right.Addresses);
}
