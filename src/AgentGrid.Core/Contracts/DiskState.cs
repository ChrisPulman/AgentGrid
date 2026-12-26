// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Says whether a host has room for the files that agents write.</summary>
internal enum DiskState
{
    /// <summary>There is enough, or the host does not say.</summary>
    Fine = 0,

    /// <summary>It runs out soon.</summary>
    Low = 1,

    /// <summary>There is next to nothing left, so no agent works there.</summary>
    Full = 2,
}
