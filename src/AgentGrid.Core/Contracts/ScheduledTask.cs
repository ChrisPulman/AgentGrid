// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Contracts;

/// <summary>Is a task that starts at a set time.</summary>
/// <param name="Id">Its identity.</param>
/// <param name="Prompt">What to do.</param>
/// <param name="Repeat">How often it runs.</param>
/// <param name="Start">The first time, as the clock of the user shows it. Later runs keep its time of day.</param>
internal sealed record ScheduledTask(Guid Id, string Prompt, ScheduleRepeat Repeat, DateTime Start)
{
    /// <summary>Gets the per-occurrence limits, enforced even while the Master is offline.</summary>
    public TaskBudget? Budget { get; init; }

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

    /// <summary>Gets why it could not start when it was due, or an empty string.</summary>
    public string Problem { get; init; } = string.Empty;

    /// <summary>Joins what two computers know about the same tasks.</summary>
    /// <param name="tasks">The tasks as they should be.</param>
    /// <param name="known">The tasks as another computer knows them.</param>
    /// <returns>The first ones, with the latest times of both.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ScheduledTask[] Join(ScheduledTask[] tasks, ScheduledTask[] known) =>
        Array.ConvertAll(tasks, task => Array.Find(known, item => item.Id == task.Id) is { } other ? task.Join(other) : task);

    /// <summary>Takes over when the task ran at another computer.</summary>
    /// <param name="other">The task as that computer knows it.</param>
    /// <returns>This task with the later times of both, or as it is when the user has changed it since then.</returns>
    internal ScheduledTask Join(ScheduledTask other)
    {
        if (Strip(this) != Strip(other))
        {
            return this;
        }

        // A task that does not run again has no next time, and that comes after every other one.
        return this with
        {
            Last = Last is null || other.Last > Last ? other.Last : Last,
            Next = Next < other.Next || other.Next is null ? other.Next : Next,
            Problem = other.Problem,
        };
    }

    /// <summary>Leaves only what the user has chosen.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The task without its times.</returns>
    private static ScheduledTask Strip(ScheduledTask task) => task with { Next = null, Last = null, Problem = string.Empty };
}
