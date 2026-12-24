// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>Says when a host must not go to sleep by itself.</summary>
internal enum AwakeMode
{
    /// <summary>While agents work or wait. The computer sleeps as usual when there is nothing to do.</summary>
    Working = 0,

    /// <summary>As long as the node runs, so that the grid can always reach it.</summary>
    Always = 1,

    /// <summary>The computer's own settings decide alone.</summary>
    Never = 2,
}
