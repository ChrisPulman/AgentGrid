// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>Controls the urgency of tool-call announcements.</summary>
internal enum ToolAnnouncementMode
{
    /// <summary>Does not announce tool calls.</summary>
    Off = 0,

    /// <summary>Waits for the screen reader to finish speaking.</summary>
    Polite = 1,

    /// <summary>Requests immediate announcement.</summary>
    Assertive = 2,
}
