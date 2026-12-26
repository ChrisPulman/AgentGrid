// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds what the user wants done after the task of a conversation, in this order.</summary>
/// <param name="thread">The conversation.</param>
/// <param name="owner">Does what the user chooses.</param>
internal sealed class TaskQueueViewModel(ThreadViewModel thread, IQueueOwner owner) : ViewModel
{
    /// <summary>Whether the user starts the next task although the last one was not completed.</summary>
    private bool _isReleased;

    /// <summary>Gets the tasks.</summary>
    public ObservableCollection<QueuedTaskViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether there are tasks.</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>Gets a value indicating whether the queue waits for the user, because the last task was stopped or has failed.</summary>
    public bool IsHeld => !thread.IsActive && thread.Main.Phase != RunPhase.Completed && !_isReleased;

    /// <summary>Gets a value indicating whether a task runs.</summary>
    public bool IsRunning => thread.IsActive;

    /// <summary>Gets when the next task starts.</summary>
    public string Text => (IsRunning, IsHeld) switch
    {
        (true, _) => "Next, when this task is done",
        (_, true) => "The last task was not completed, so the next one waits for you",
        _ => "Starts as soon as an orchestrator is ready",
    };

    /// <summary>Starts the next task although the last one was not completed.</summary>
    internal void Release()
    {
        _isReleased = true;
        Show();
        owner.Advance(thread);
    }

    /// <summary>Adds a task at the end.</summary>
    /// <param name="task">The task.</param>
    internal void Add(QueuedTask task)
    {
        Items.Add(new(task, this));
        Show();
    }

    /// <summary>Takes a task out of the queue.</summary>
    /// <param name="item">The task.</param>
    internal void Remove(QueuedTaskViewModel item)
    {
        _ = Items.Remove(item);
        Show();
        owner.SaveQueues();
    }

    /// <summary>Notes that the next task has started.</summary>
    internal void OnStarted()
    {
        _isReleased = false;
        Remove(Items[0]);
    }

    /// <summary>Moves a task one place up.</summary>
    /// <param name="item">The task.</param>
    internal void MoveUp(QueuedTaskViewModel item)
    {
        var place = Items.IndexOf(item);
        if (place <= 0)
        {
            return;
        }

        Items.Move(place, place - 1);
        owner.SaveQueues();
    }

    /// <summary>Gives the text of a task to the one that runs now.</summary>
    /// <param name="item">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Steer(QueuedTaskViewModel item) => owner.Steer(thread, item);

    /// <summary>Puts the text of a task back into the box.</summary>
    /// <param name="item">The task.</param>
    internal void Edit(QueuedTaskViewModel item)
    {
        if (owner.TryEdit(item))
        {
            Remove(item);
        }
    }

    /// <summary>Lists the tasks to save them. They follow the task that runs now.</summary>
    /// <param name="tasks">The target.</param>
    internal void Save(List<QueuedTask> tasks)
    {
        foreach (var item in Items)
        {
            tasks.Add(item.Task with { TaskId = thread.TaskId });
        }
    }

    /// <summary>Tells the views what has changed.</summary>
    internal void Show()
    {
        Raise(nameof(HasItems));
        Raise(nameof(IsHeld));
        Raise(nameof(IsRunning));
        Raise(nameof(Text));
    }
}
