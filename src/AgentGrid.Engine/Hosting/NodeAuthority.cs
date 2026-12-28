// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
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
    /// <summary>What a caller with a wrong code hears.</summary>
    private const string WrongCode = "The pairing code is wrong or has expired. Create a new one on the host.";

    /// <summary>How long a pairing code works.</summary>
    private static readonly TimeSpan OfferLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Makes sure that a pairing code works once.</summary>
    private readonly Lock _gate = new();

    /// <summary>The hash of the secret for programs of the same user.</summary>
    private readonly string _localHash = Secrets.Hash(store.LoadLocalToken());

    /// <summary>Gets the node profile holding owner approvals.</summary>
    internal string Folder => store.Folder;

    /// <summary>Gets the process-only credential used by the local orchestrator.</summary>
    internal string ProviderToken { get; } = Secrets.CreateToken();

    /// <summary>Accepts a pairing code for a while. An older code stops working.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="ticket">The code and its short form.</param>
    internal static void Offer(NodeStore store, TimeProvider timeProvider, PairingTicket ticket)
    {
        var (master, host) = ShortCode.Prove(ticket.ShortCode, ticket.Fingerprint);
        store.SaveOffer(new(Secrets.Hash(ticket.Code), timeProvider.GetUtcNow() + OfferLifetime) { ShortHash = Secrets.Hash(master), Proof = host });
    }

    /// <summary>Checks who is calling.</summary>
    /// <param name="greeting">What the caller presents.</param>
    /// <param name="grant">What a caller gets that was just paired.</param>
    /// <param name="access">What the caller may do.</param>
    /// <returns>Why the caller is refused, or an empty string.</returns>
    internal string Check(Greeting greeting, out Grant grant, out PeerAccess access)
    {
        grant = Grant.None;
        access = default;
        if (greeting.Version < ProtocolLimits.Version)
        {
            return "AgentGrid on your computer is older than on this host. Update it on your computer.";
        }

        var hash = Secrets.Hash(greeting.Credential);
        string problem;
        lock (_gate)
        {
            // The files are read each time, so that revoking a master takes effect at once.
            access = greeting.IsPairing ? default : Identify(hash);
            problem = access.Role == PeerRole.None ? "This master is not paired with the host." : string.Empty;
            problem = greeting.IsPairing ? Pair(hash, greeting.MasterName, out grant, out access) : problem;
        }

        if (problem.Length > 0 || greeting.Version == ProtocolLimits.Version)
        {
            return problem;
        }

        // A newer master cannot work with this host, but it can bring the version that this host lacks.
        if (access.Role != PeerRole.Master)
        {
            access = default;
            return "AgentGrid on this host is older than on yours. A master has to update it.";
        }

        access = access with { Role = PeerRole.Updater };
        return string.Empty;
    }

    /// <summary>Checks whether a peer that was accepted earlier may stay.</summary>
    /// <param name="access">The peer.</param>
    /// <returns>Whether it may.</returns>
    internal bool IsStillAllowed(PeerAccess access) => Identify(access.Hash).Role == (access.Role == PeerRole.Updater ? PeerRole.Master : access.Role);

    /// <summary>Checks whether a secret belongs to a master.</summary>
    /// <param name="hash">The hash of the secret.</param>
    /// <returns>Whether it does.</returns>
    internal bool IsMaster(string hash) =>
        IsOwn(hash) || Array.Exists(store.LoadMasters(), master => Secrets.AreEqual(master.TokenHash, hash));

    /// <summary>Finds out who has a secret.</summary>
    /// <param name="hash">The hash of the secret.</param>
    /// <returns>The peer.</returns>
    private PeerAccess Identify(string hash)
    {
        if (Secrets.AreEqual(hash, Secrets.Hash(ProviderToken)))
        {
            return new(PeerRole.Master, _localHash, true) { IsProviderLink = true };
        }

        if (IsMaster(hash))
        {
            return new(PeerRole.Master, hash, IsOwn(hash));
        }

        // A host is trusted only as long as the master that introduced it. It uses the secret from one of its masters for all of them.
        var master = grid.FindMaster(hash);
        return master.Length > 0 && IsMaster(master) ? new(PeerRole.Host, hash, IsOwn(master) || grid.IsShared(_localHash, hash)) : default;
    }

    /// <summary>Checks whether a secret belongs to the user of this host.</summary>
    /// <param name="hash">The hash of the secret.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsOwn(string hash) => Secrets.AreEqual(hash, _localHash);

    /// <summary>Pairs a master.</summary>
    /// <param name="codeHash">The hash of the code it presents.</param>
    /// <param name="masterName">The master's name.</param>
    /// <param name="grant">What the master gets.</param>
    /// <param name="access">What the master may do.</param>
    /// <returns>Why the master is refused, or an empty string.</returns>
    private string Pair(string codeHash, string masterName, out Grant grant, out PeerAccess access)
    {
        grant = Grant.None;
        access = default;
        var now = timeProvider.GetUtcNow();
        if (store.LoadOffer() is not { } offer || offer.ExpiresAt < now)
        {
            return WrongCode;
        }

        var isShort = Secrets.AreEqual(offer.ShortHash, codeHash);
        if (!isShort && !Secrets.AreEqual(offer.CodeHash, codeHash))
        {
            return WrongCode;
        }

        store.DeleteOffer();
        grant = new(Secrets.CreateToken(), isShort ? offer.Proof : string.Empty);
        access = new(PeerRole.Master, Secrets.Hash(grant.Token), IsOwn: false);
        store.SaveMasters([.. store.LoadMasters(), new(masterName, access.Hash, now)]);
        return string.Empty;
    }
}
