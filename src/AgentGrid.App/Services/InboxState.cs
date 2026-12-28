// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Stores local organisation with a conversation, independently of the live provider session.</summary>
internal sealed record InboxState
{
    /// <summary>Gets the persistent pin.</summary>
    public bool Pinned { get; init; }

    /// <summary>Gets whether the latest change is unread.</summary>
    public bool Unread { get; init; }

    /// <summary>Gets whether the user settled this activity until the next update.</summary>
    public bool Settled { get; init; }

    /// <summary>Gets whether the user archived this conversation.</summary>
    public bool Archived { get; init; }

    /// <summary>Gets the absolute wake time.</summary>
    public DateTimeOffset WakeAt { get; init; }

    /// <summary>Gets the time of the latest event.</summary>
    public DateTimeOffset Updated { get; init; }

    /// <summary>Gets the lane of the most recent attention event.</summary>
    public LaneKey Lane { get; init; }

    /// <summary>Gets the optional local project grouping independent of the task checkout.</summary>
    public Guid? Group { get; init; }
}
