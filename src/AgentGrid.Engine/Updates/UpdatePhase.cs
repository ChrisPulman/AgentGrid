// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Updates;

/// <summary>Says what is happening to the programs in a folder.</summary>
internal enum UpdatePhase
{
    /// <summary>The files are being replaced.</summary>
    Switching = 0,

    /// <summary>The new version is in place and has to prove itself.</summary>
    Trial = 1,

    /// <summary>The old version is being put back.</summary>
    Returning = 2,
}
