// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Sums up the checks of a pull request.</summary>
internal enum CheckState
{
    /// <summary>There are no checks.</summary>
    None = 0,

    /// <summary>Some checks still run.</summary>
    Pending = 1,

    /// <summary>All checks passed.</summary>
    Passed = 2,

    /// <summary>A check failed.</summary>
    Failed = 3,
}
