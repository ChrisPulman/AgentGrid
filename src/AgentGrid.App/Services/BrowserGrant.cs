// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.App.Services;

/// <summary>Holds an ephemeral browser credential and a single outstanding action ticket.</summary>
/// <param name="clock">The expiry clock.</param>
internal sealed class BrowserGrant(TimeProvider clock)
{
    /// <summary>The entropy of each credential and ticket.</summary>
    private const int SecretBytes = 32;

    /// <summary>Invitation lifetime in minutes.</summary>
    private const int GrantMinutes = 30;

    /// <summary>The maximum action ticket age.</summary>
    private static readonly TimeSpan _ticketLifetime = TimeSpan.FromMinutes(1);

    /// <summary>Serializes revocation and ticket consumption.</summary>
    private readonly Lock _sync = new();

    /// <summary>The monotonic creation time.</summary>
    private readonly long _created = clock.GetTimestamp();

    /// <summary>The only outstanding ticket.</summary>
    private string _ticket = string.Empty;

    /// <summary>The state bound to that ticket.</summary>
    private string _revision = string.Empty;

    /// <summary>The monotonic ticket creation time.</summary>
    private long _ticketCreated;

    /// <summary>Whether all access has been withdrawn.</summary>
    private bool _revoked;

    /// <summary>Gets the maximum grant age.</summary>
    internal static TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(GrantMinutes);

    /// <summary>Gets the secret shown only on the desktop.</summary>
    internal string Secret { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes));

    /// <summary>Checks an in-memory credential.</summary>
    /// <param name="secret">The presented secret.</param>
    /// <returns>Whether access remains authorized.</returns>
    internal bool Authorizes(string secret)
    {
        lock (_sync)
        {
            var age = clock.GetElapsedTime(_created);
            return !_revoked && age >= TimeSpan.Zero && age < Lifetime && secret.Length == Secret.Length
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(secret), Encoding.ASCII.GetBytes(Secret));
        }
    }

    /// <summary>Replaces any earlier action ticket.</summary>
    /// <param name="revision">The displayed task revision.</param>
    /// <returns>A one-use ticket.</returns>
    internal string Issue(string revision)
    {
        lock (_sync)
        {
            _revision = revision;
            _ticketCreated = clock.GetTimestamp();
            return _ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecretBytes));
        }
    }

    /// <summary>Consumes a ticket before any action is attempted.</summary>
    /// <param name="secret">The credential.</param>
    /// <param name="ticket">The one-use ticket.</param>
    /// <param name="revision">The current task revision.</param>
    /// <returns>Whether the displayed state is still current.</returns>
    internal bool Consume(string secret, string ticket, string revision)
    {
        lock (_sync)
        {
            var age = clock.GetElapsedTime(_ticketCreated);
            var valid = Authorizes(secret) && ticket.Length > 0 && ticket == _ticket && revision == _revision && age >= TimeSpan.Zero && age < _ticketLifetime;
            _ticket = string.Empty;
            return valid;
        }
    }

    /// <summary>Immediately removes every capability.</summary>
    internal void Revoke()
    {
        lock (_sync)
        {
            _revoked = true;
            _ticket = string.Empty;
        }
    }
}
