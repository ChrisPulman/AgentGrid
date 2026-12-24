// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Describes a master's connection to a node.</summary>
internal enum LinkState
{
    /// <summary>The link is not connected and will try again.</summary>
    Offline = 0,

    /// <summary>The link is connecting.</summary>
    Connecting = 1,

    /// <summary>The link is ready.</summary>
    Online = 2,

    /// <summary>The node refused the credentials, so trying again is pointless.</summary>
    Refused = 3,

    /// <summary>The node speaks an older protocol, so it can only be updated.</summary>
    Outdated = 4,
}
