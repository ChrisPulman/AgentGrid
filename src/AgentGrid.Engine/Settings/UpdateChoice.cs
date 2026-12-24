// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>Says whether a master may update this host.</summary>
internal enum UpdateChoice
{
    /// <summary>A newer version is installed as soon as no agent works.</summary>
    Automatic = 0,

    /// <summary>A newer version waits until the owner of the host agrees.</summary>
    Ask = 1,

    /// <summary>Masters cannot update the host.</summary>
    Never = 2,
}
