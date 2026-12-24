// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Says how far the update of a host is. The numbers cross the link and never change.</summary>
internal enum UpdateState
{
    /// <summary>There is nothing to do.</summary>
    None = 0,

    /// <summary>The host needs files.</summary>
    Receiving = 1,

    /// <summary>The host tries the new version next to the old one.</summary>
    Checking = 2,

    /// <summary>The host waits until its agents have finished.</summary>
    Waiting = 3,

    /// <summary>The owner of the host has to agree.</summary>
    Asking = 4,

    /// <summary>The host replaces its programs and starts again.</summary>
    Installing = 5,

    /// <summary>The new version did not work, so the host keeps the one it has.</summary>
    Failed = 6,

    /// <summary>The host cannot or may not update itself.</summary>
    Refused = 7,
}
