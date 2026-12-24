// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Hosting;

/// <summary>States what a peer may ask of this host.</summary>
internal enum PeerRole
{
    /// <summary>The peer is not known.</summary>
    None = 0,

    /// <summary>The peer is a paired master or a program of this host's own user.</summary>
    Master = 1,

    /// <summary>The peer is another host that a master introduced. It may only hand out work.</summary>
    Host = 2,

    /// <summary>The peer is a master with a newer protocol. It may only update this host.</summary>
    Updater = 3,
}
