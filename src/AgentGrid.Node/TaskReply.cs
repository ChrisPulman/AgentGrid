// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>A JSON response or numbered event.</summary>
/// <param name="TaskId">The stable identifier.</param>
/// <param name="Type">The event or response type.</param>
/// <param name="Text">The public text.</param>
internal sealed record TaskReply(Guid TaskId, string Type, string Text)
{
    /// <summary>Gets the run phase.</summary>
    public string Phase { get; init; } = string.Empty;

    /// <summary>Gets the retained answer.</summary>
    public string Answer { get; init; } = string.Empty;

    /// <summary>Gets unanswered questions.</summary>
    public TaskQuestion[] Questions { get; init; } = [];

    /// <summary>Gets the event sequence.</summary>
    public uint Sequence { get; init; }

    /// <summary>Gets the lane.</summary>
    public int Lane { get; init; }
}
