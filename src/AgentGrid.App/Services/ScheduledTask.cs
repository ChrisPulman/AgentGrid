// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Is a task that starts at a set time.</summary>
/// <param name="Id">Its identity.</param>
/// <param name="Prompt">What to do.</param>
/// <param name="Repeat">How often it runs.</param>
/// <param name="Start">The first time, as the clock of this computer shows it. Later runs keep its time of day.</param>
internal sealed record ScheduledTask(Guid Id, string Prompt, ScheduleRepeat Repeat, DateTime Start)
{
    /// <summary>Gets the project, or an empty identifier for a task without one.</summary>
    public Guid ProjectId { get; init; }

    /// <summary>Gets a value indicating whether the grid goes on until the goal is reached.</summary>
    public bool IsGoal { get; init; }

    /// <summary>Gets a value indicating whether the task starts by itself.</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>Gets when it runs next, or <see langword="null"/> when it does not run again.</summary>
    public DateTimeOffset? Next { get; init; }

    /// <summary>Gets when it ran last, or <see langword="null"/> when it has not yet.</summary>
    public DateTimeOffset? Last { get; init; }
}
