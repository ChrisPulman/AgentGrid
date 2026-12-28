// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Runs;

/// <summary>Allows one local process to use a native conversation at a time.</summary>
internal sealed class SessionLeases
{
    /// <summary>Serializes acquisition, additional identities and release.</summary>
    private readonly Lock _gate = new();

    /// <summary>Active conversation identities across every installation alias.</summary>
    private readonly Dictionary<string, Lease> _sessions = [with(StringComparer.Ordinal)];

    /// <summary>Reserves a known conversation or a new process awaiting its conversation ID.</summary>
    /// <param name="sessionId">The provider conversation, or empty for a new one.</param>
    /// <returns>The reservation, or null when another process owns the conversation.</returns>
    internal IDisposable? TryAcquire(string sessionId)
    {
        sessionId = Normalize(sessionId);
        lock (_gate)
        {
            if (sessionId.Length > 0 && _sessions.ContainsKey(sessionId))
            {
                return null;
            }

            var lease = new Lease(this);
            if (sessionId.Length > 0)
            {
                _sessions.Add(sessionId, lease);
                lease.Identities.Add(sessionId);
            }

            return lease;
        }
    }

    /// <summary>Reserves an identity reported by a new process without releasing earlier identities.</summary>
    /// <param name="reservation">The process reservation from this registry.</param>
    /// <param name="sessionId">The newly reported conversation.</param>
    /// <returns>Whether this process owns the identity.</returns>
    internal bool TryBind(IDisposable reservation, string sessionId)
    {
        sessionId = Normalize(sessionId);
        lock (_gate)
        {
            if (reservation is not Lease lease || !ReferenceEquals(lease.Owner, this) || lease.Released || sessionId.Length == 0)
            {
                return false;
            }

            if (_sessions.TryGetValue(sessionId, out var existing))
            {
                return ReferenceEquals(existing, lease);
            }

            _sessions.Add(sessionId, lease);
            lease.Identities.Add(sessionId);
            return true;
        }
    }

    /// <summary>Uses one key for alternate spellings of provider UUIDs.</summary>
    /// <param name="sessionId">The provider identity.</param>
    /// <returns>The canonical UUID or unchanged opaque identity.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Normalize(string sessionId) => Guid.TryParse(sessionId, out var id) ? id.ToString("D") : sessionId;

    /// <summary>Returns every conversation reserved by one completed process.</summary>
    /// <param name="lease">The ending reservation.</param>
    private void Release(Lease lease)
    {
        lock (_gate)
        {
            if (lease.Released)
            {
                return;
            }

            lease.Released = true;
            foreach (var identity in lease.Identities)
            {
                _ = _sessions.Remove(identity);
            }

            lease.Identities.Clear();
        }
    }

    /// <summary>Retains all identities observed during one process lifetime.</summary>
    /// <param name="owner">The creating registry.</param>
    private sealed class Lease(SessionLeases owner) : IDisposable
    {
        /// <summary>Gets the creating registry.</summary>
        internal SessionLeases Owner => owner;

        /// <summary>Gets identities still owned by this process.</summary>
        internal List<string> Identities { get; } = [];

        /// <summary>Gets or sets whether the process has ended.</summary>
        internal bool Released { get; set; }

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void Dispose() => owner.Release(this);
    }
}
