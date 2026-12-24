// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Says whether a firewall lets other computers through.</summary>
internal enum FirewallState
{
    /// <summary>Nothing stands in the way.</summary>
    Open = 0,

    /// <summary>The firewall blocks them, and AgentGrid can change that with the user's permission.</summary>
    Closed = 1,

    /// <summary>There is a firewall, and a person has to look at it.</summary>
    Unsure = 2,

    /// <summary>There is no firewall that AgentGrid knows, or it did not answer. That does not mean that nothing is in the way.</summary>
    Unknown = 3,
}
