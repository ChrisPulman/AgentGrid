// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Says how far the private network on this computer is.</summary>
internal enum TailnetState
{
    /// <summary>Tailscale is not installed.</summary>
    Missing = 0,

    /// <summary>Tailscale is installed, but its service does not answer.</summary>
    Stopped = 1,

    /// <summary>Nobody has signed in, or the connection is turned off.</summary>
    Disconnected = 2,

    /// <summary>An administrator of the network has to approve this computer.</summary>
    WaitsForApproval = 3,

    /// <summary>This computer is in the network.</summary>
    Connected = 4,
}
