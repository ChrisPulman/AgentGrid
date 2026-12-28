// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Local operations that can be retried independently.</summary>
internal enum GroupOperation
{
    /// <summary>Inspect only.</summary>
    Inspect = 0,

    /// <summary>Create or select the aligned task branch.</summary>
    Align = 1,

    /// <summary>Capture the current files.</summary>
    Begin = 2,

    /// <summary>Finish the capture.</summary>
    Seal = 3,

    /// <summary>Review a completed checkpoint.</summary>
    Restore = 4,
}
