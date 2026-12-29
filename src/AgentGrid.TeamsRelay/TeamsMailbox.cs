// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Teams;

namespace AgentGrid.TeamsRelay;

/// <summary>One connected Master. No inbound command is delivered twice or handed to a replacement session.</summary>
/// <param name="clock">Lease and retention clock.</param>
internal sealed class TeamsMailbox(TimeProvider clock)
{
    /// <summary>Maximum retained activities.</summary>
    private const int Capacity = 4096;

    /// <summary>Maximum undelivered commands.</summary>
    private const int Backlog = 128;

    /// <summary>Maximum age of a command and a Master heartbeat.</summary>
    private static readonly TimeSpan _lease = TimeSpan.FromSeconds(30);

    /// <summary>Replay and reply window.</summary>
    private static readonly TimeSpan _retention = TimeSpan.FromHours(24);

    /// <summary>Serializes arrival and delivery.</summary>
    private readonly Lock _gate = new();

    /// <summary>Commands awaiting delivery.</summary>
    private readonly Queue<(TeamsDelivery Delivery, DateTimeOffset Created)> _pending = new();

    /// <summary>Recent Teams activity identities.</summary>
    private readonly Dictionary<(Guid Tenant, string Conversation, string Id), DateTimeOffset> _seen = [];

    /// <summary>Verified delivery addresses indexed by opaque handles.</summary>
    private readonly Dictionary<Guid, (TeamsAddress Address, DateTimeOffset Created)> _routes = [];

    /// <summary>Active Master session.</summary>
    private Guid _session;

    /// <summary>Most recent authenticated poll.</summary>
    private DateTimeOffset _lastPoll;

    /// <summary>Enqueues one activity for a connected Master.</summary>
    /// <param name="message">Verified activity.</param>
    /// <param name="address">Trusted reply address.</param>
    /// <returns>Whether the activity was accepted or already seen.</returns>
    internal bool TryPost(TeamsInbound message, TeamsAddress address)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            Prune(now);
            var key = (message.Tenant, message.Conversation, message.Id);
            if (_seen.ContainsKey(key))
            {
                return true;
            }

            if (_session == Guid.Empty || now - _lastPoll >= _lease || _pending.Count >= Backlog || _seen.Count >= Capacity)
            {
                return false;
            }

            var route = Guid.NewGuid();
            _seen.Add(key, now);
            _routes.Add(route, (address, now));
            _pending.Enqueue((new(route, message), now));
            return true;
        }
    }

    /// <summary>Leases the mailbox and removes the next fresh command.</summary>
    /// <param name="session">Master session.</param>
    /// <param name="delivery">Pending command if present.</param>
    /// <returns>Whether the lease is owned by this Master.</returns>
    internal bool Poll(Guid session, out TeamsDelivery? delivery)
    {
        lock (_gate)
        {
            delivery = null;
            var now = clock.GetUtcNow();
            if (_session != session)
            {
                if (_session != Guid.Empty && now - _lastPoll < _lease)
                {
                    return false;
                }

                _pending.Clear();
                _routes.Clear();
                _session = session;
            }

            _lastPoll = now;
            while (_pending.TryDequeue(out var item))
            {
                if (now - item.Created >= _lease)
                {
                    continue;
                }

                delivery = item.Delivery;
                break;
            }

            return true;
        }
    }

    /// <summary>Looks up an unexpired route for the active Master.</summary>
    /// <param name="session">Current session.</param>
    /// <param name="route">Delivery handle.</param>
    /// <returns>Trusted address if available.</returns>
    internal TeamsAddress? Find(Guid session, Guid route)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            return session == _session && now - _lastPoll < _lease
                && _routes.TryGetValue(route, out var item) && now - item.Created < _retention
                ? item.Address
                : null;
        }
    }

    /// <summary>Drops queued commands and routes for the departing session.</summary>
    /// <param name="session">Current Master.</param>
    internal void Disconnect(Guid session)
    {
        lock (_gate)
        {
            if (_session == session)
            {
                _session = Guid.Empty;
                _pending.Clear();
                _routes.Clear();
            }
        }
    }

    /// <summary>Removes expired reply routes and replay identifiers.</summary>
    /// <param name="now">Current UTC time.</param>
    private void Prune(DateTimeOffset now)
    {
        foreach (var entry in _seen)
        {
            if (now - entry.Value >= _retention)
            {
                _ = _seen.Remove(entry.Key);
            }
        }

        foreach (var entry in _routes)
        {
            if (now - entry.Value.Created >= _retention)
            {
                _ = _routes.Remove(entry.Key);
            }
        }
    }
}
