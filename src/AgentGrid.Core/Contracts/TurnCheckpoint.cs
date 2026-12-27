// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A retained turn that can be reviewed before recovery.</summary>
internal sealed record TurnCheckpoint
{
    /// <summary>Gets the checkpoint.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the task.</summary>
    public Guid TaskId { get; init; }

    /// <summary>Gets when the turn started.</summary>
    public DateTimeOffset Created { get; init; }

    /// <summary>Gets the paths changed during the turn.</summary>
    public string[] Paths { get; init; } = [];

    /// <summary>Gets the conversation before the turn, used only for a new session.</summary>
    public string History { get; init; } = string.Empty;

    /// <summary>Gets whether the completed turn has a recoverable file baseline.</summary>
    public bool IsComplete { get; init; }
}
