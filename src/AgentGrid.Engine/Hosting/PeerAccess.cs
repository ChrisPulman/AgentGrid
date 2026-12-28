// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Hosting;

/// <summary>Identifies a peer that proved who it is.</summary>
/// <param name="Role">What it may do.</param>
/// <param name="Hash">The hash of its secret.</param>
/// <param name="IsOwn">Whether it works for the user of this host: a program of that user, or a host that such a program introduced.</param>
internal readonly record struct PeerAccess(PeerRole Role, string Hash, bool IsOwn)
{
    /// <summary>Gets whether this is the orchestrator's private provider connection.</summary>
    internal bool IsProviderLink { get; init; }
}
