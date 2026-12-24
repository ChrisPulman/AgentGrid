// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Names the color that shows how something is.</summary>
internal enum Tone
{
    /// <summary>Nothing happens.</summary>
    Idle = 0,

    /// <summary>Work is going on.</summary>
    Busy = 1,

    /// <summary>All is well.</summary>
    Good = 2,

    /// <summary>The user should have a look.</summary>
    Warning = 3,

    /// <summary>Something failed.</summary>
    Bad = 4,
}
