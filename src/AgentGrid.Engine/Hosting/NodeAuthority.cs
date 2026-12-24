// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Hosting;

/// <summary>Decides who may use this host.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="grid">The other hosts.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class NodeAuthority(NodeStore store, GridDirectory grid, TimeProvider timeProvider)
{
    /// <summary>How long a pairing code works.</summary>
    private static readonly TimeSpan OfferLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Makes sure that a pairing code works once.</summary>
    private readonly Lock _gate = new();

    /// <summary>The hash of the secret for programs of the same user.</summary>
    private readonly string _localHash = Secrets.Hash(store.LoadLocalToken());

    /// <summary>Creates a pairing code. An older code stops working.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <returns>The code.</returns>
    internal static string CreateOffer(NodeStore store, TimeProvider timeProvider)
    {
        var code = Secrets.CreateCode();
        store.SaveOffer(new(Secrets.Hash(code), timeProvider.GetUtcNow() + OfferLifetime));
        return code;
    }

    /// <summary>Checks who is calling.</summary>
    /// <param name="greeting">What the caller presents.</param>
    /// <param name="token">The new secret of a caller that was just paired, or an empty string.</param>
    /// <param name="access">What the caller may do.</param>
    /// <returns>Why the caller is refused, or an empty string.</returns>
    internal string Check(Greeting greeting, out string token, out PeerAccess access)
    {
        token = string.Empty;
        access = default;
        if (greeting.Version != ProtocolLimits.Version)
        {
            return "The two sides run versions of AgentGrid that do not match.";
        }

        var hash = Secrets.Hash(greeting.Credential);
        lock (_gate)
        {
            if (greeting.IsPairing)
            {
                return Pair(hash, greeting.MasterName, out token, out access);
            }

            // The files are read each time, so that revoking a master takes effect at once.
            access = Identify(hash);
            return access.Role == PeerRole.None ? "This master is not paired with the host." : string.Empty;
        }
    }

    /// <summary>Checks whether a peer that was accepted earlier may stay.</summary>
    /// <param name="access">The peer.</param>
    /// <returns>Whether it may.</returns>
    internal bool IsStillAllowed(PeerAccess access) => Identify(access.Hash).Role == access.Role;

    /// <summary>Finds out who has a secret.</summary>
    /// <param name="hash">The hash of the secret.</param>
    /// <returns>The peer.</returns>
    private PeerAccess Identify(string hash)
    {
        if (IsMaster(hash))
        {
            return new(PeerRole.Master, hash);
        }

        // A host is trusted only as long as the master that introduced it.
        var master = grid.FindMaster(hash);
        return master.Length > 0 && IsMaster(master) ? new(PeerRole.Host, hash) : default;
    }

    /// <summary>Checks whether a secret belongs to a master.</summary>
    /// <param name="hash">The hash of the secret.</param>
    /// <returns>Whether it does.</returns>
    private bool IsMaster(string hash) =>
        Secrets.AreEqual(hash, _localHash) || Array.Exists(store.LoadMasters(), master => Secrets.AreEqual(master.TokenHash, hash));

    /// <summary>Pairs a master.</summary>
    /// <param name="codeHash">The hash of the code it presents.</param>
    /// <param name="masterName">The master's name.</param>
    /// <param name="token">The master's new secret.</param>
    /// <param name="access">What the master may do.</param>
    /// <returns>Why the master is refused, or an empty string.</returns>
    private string Pair(string codeHash, string masterName, out string token, out PeerAccess access)
    {
        token = string.Empty;
        access = default;
        var now = timeProvider.GetUtcNow();
        if (store.LoadOffer() is not { } offer || offer.ExpiresAt < now || !Secrets.AreEqual(offer.CodeHash, codeHash))
        {
            return "The pairing code is wrong or has expired. Create a new one on the host.";
        }

        store.DeleteOffer();
        token = Secrets.CreateToken();
        access = new(PeerRole.Master, Secrets.Hash(token));
        store.SaveMasters([.. store.LoadMasters(), new(masterName, access.Hash, now)]);
        return string.Empty;
    }
}
