// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Says who replaces the programs of a host.</summary>
internal enum UpdateRoute
{
    /// <summary>Nobody can. The user who runs the node may not change the program folder.</summary>
    None = 0,

    /// <summary>The program that runs the node.</summary>
    InPlace = 1,

    /// <summary>The Windows service, which has the rights that the node lacks.</summary>
    Service = 2,

    /// <summary>The owner of the host, who has to confirm it to Windows.</summary>
    Owner = 3,
}
