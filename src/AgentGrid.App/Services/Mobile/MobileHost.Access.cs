// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Issues and revokes device credentials.</summary>
internal sealed partial class MobileHost
{
    /// <summary>Maximum registrations per profile.</summary>
    private const int DeviceLimit = 32;

    /// <summary>Maximum display name length.</summary>
    private const int NameLimit = 80;

    /// <summary>Lifetime of a one-use invitation.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    /// <summary>Replaces any pending invitation.</summary>
    /// <param name="mayReview">Allow file review.</param>
    /// <param name="mayAnswer">Allow decisions.</param>
    /// <param name="mayQueue">Allow follow-ups.</param>
    /// <param name="alerts">Allow push registration.</param>
    /// <returns>Single-use pairing line.</returns>
    /// <exception cref="InvalidOperationException">The listener is disabled or full.</exception>
    internal string Offer(bool mayReview, bool mayAnswer, bool mayQueue, bool alerts)
    {
        lock (_gate)
        {
            if (!Enabled || _profile.Registrations.Length >= DeviceLimit)
            {
                throw new InvalidOperationException("Enable mobile access and check there is space for another device.");
            }

            var code = Secrets.CreateToken();
            var grants = new MobileDevice(string.Empty, string.Empty, default) { MayReview = mayReview, MayAnswer = mayAnswer, MayQueue = mayQueue, Alerts = alerts };
            _offer = new(grants, Secrets.Hash(code));
            Expires = _clock.GetUtcNow() + Lifetime;
            return new PairingTicket(Address, Port, code, _fingerprint).ToString();
        }
    }

    /// <summary>Withdraws an unused invitation.</summary>
    internal void CancelOffer()
    {
        lock (_gate)
        {
            _offer = null;
            Expires = DateTimeOffset.MinValue;
        }
    }

    /// <summary>Checks whether the editor still holds the outstanding invitation.</summary>
    /// <param name="ticket">The ticket held in memory by the editor.</param>
    /// <returns>Whether the ticket is still live and has not been replaced.</returns>
    internal bool IsCurrentOffer(string ticket)
    {
        lock (_gate)
        {
            return Enabled && _offer is not null && _clock.GetUtcNow() < Expires
                && PairingTicket.TryParse(ticket, out var parsed)
                && Secrets.AreEqual(_offer.Hash, Secrets.Hash(parsed.Code));
        }
    }

    /// <summary>Removes a registration and its delivery history.</summary>
    /// <param name="deviceId">Device selected by the owner.</param>
    internal void Revoke(string deviceId)
    {
        lock (_gate)
        {
            Save(_profile with
            {
                Registrations = Array.FindAll(_profile.Registrations, entry => entry.Device.Id != deviceId),
                Receipts = Array.FindAll(_profile.Receipts, entry => entry.DeviceId != deviceId),
            });
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Redeems an invitation atomically.</summary>
    /// <param name="name">Phone display name.</param>
    /// <param name="token">One-use secret.</param>
    /// <returns>Credential or generic rejection.</returns>
    private MobileReply Pair(string name, string token)
    {
        MobileReply reply;
        lock (_gate)
        {
            if (_offer is null || _clock.GetUtcNow() >= Expires || !Secrets.AreEqual(_offer.Hash, Secrets.Hash(token))
                || string.IsNullOrWhiteSpace(name) || name.Length > NameLimit || Array.Exists(name.ToCharArray(), char.IsControl))
            {
                return new() { Error = "Pairing refused." };
            }

            var secret = Secrets.CreateToken();
            var hash = Secrets.Hash(secret);
            var device = _offer.Device with { Id = Secrets.DeviceId(hash), Name = name.Trim(), PairedAt = _clock.GetUtcNow() };
            Save(_profile with { Registrations = [.. _profile.Registrations, new(device, hash)] });
            CancelOffer();
            reply = new() { Text = secret, DeviceId = device.Id };
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return reply;
    }
}
