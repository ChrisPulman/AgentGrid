// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a task that waits for its turn.</summary>
/// <param name="task">The task.</param>
/// <param name="queue">The queue.</param>
internal sealed class QueuedTaskViewModel(QueuedTask task, TaskQueueViewModel queue) : ViewModel
{
    /// <summary>Gets the task.</summary>
    public QueuedTask Task => task;

    /// <summary>Gets what the user asks for.</summary>
    public string Prompt => task.Prompt;

    /// <summary>Gets what else belongs to the task.</summary>
    public string Detail => (task.IsGoal, task.Files.Length) switch
    {
        (true, 0) => "Goal",
        (true, _) => $"Goal, files: {task.Files.Length}",
        (false, 0) => string.Empty,
        _ => $"Files: {task.Files.Length}",
    };

    /// <summary>Gets a value indicating whether something else belongs to the task.</summary>
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Gets a value indicating whether this entry can go to the running task.</summary>
    public bool CanSteer => task.Prompt.Length > 0 || task.Files.Length > 0;

    /// <summary>Gives the text to the task that runs now.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Steer() => queue.Steer(this);

    /// <summary>Puts the text back into the box.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Edit() => queue.Edit(this);

    /// <summary>Moves the task one place up.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void MoveUp() => queue.MoveUp(this);

    /// <summary>Takes the task out of the queue.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove() => queue.Remove(this);
}
