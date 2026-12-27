// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds what the user wants done after the task of a conversation, in this order.</summary>
/// <param name="thread">The conversation.</param>
/// <param name="owner">Does what the user chooses.</param>
internal sealed class TaskQueueViewModel(ThreadViewModel thread, IQueueOwner owner) : ViewModel
{
    /// <summary>Whether the user starts the next task although the last one was not completed.</summary>
    private bool _isReleased;

    /// <summary>What the orchestrator of the conversation knows about the queue.</summary>
    private (Guid HostId, Guid TaskId, Guid[] Items) _told = (Guid.Empty, Guid.Empty, []);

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

    /// <summary>Gets or sets whether the user released a queue held after a failure.</summary>
    internal bool IsReleased
    {
        get => _isReleased;
        set => _isReleased = value;
    }

    /// <summary>Starts the next task although the last one was not completed.</summary>
    internal void Release()
    {
        _isReleased = true;
        Show();
        owner.SaveQueues();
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

    /// <summary>Puts a task back into the queue.</summary>
    /// <param name="item">The task.</param>
    /// <param name="place">Where it was.</param>
    internal void Return(QueuedTaskViewModel item, int place)
    {
        Items.Insert(Math.Min(place, Items.Count), item);
        Show();
        owner.SaveQueues();
    }

    /// <summary>Takes the first task out of the queue, because it has started.</summary>
    internal void OnStarted()
    {
        _isReleased = false;
        Remove(Items[0]);
    }

    /// <summary>Takes a task out of the queue, because the orchestrator has started it.</summary>
    /// <param name="orderId">The queued task.</param>
    /// <returns>Whether it was here.</returns>
    internal bool TryTake(Guid orderId)
    {
        foreach (var item in Items)
        {
            if (item.Task.Id != orderId)
            {
                continue;
            }

            _isReleased = false;
            _ = Items.Remove(item);
            Show();
            return true;
        }

        return false;
    }

    /// <summary>Gives the whole queue to another conversation.</summary>
    /// <param name="other">Its queue.</param>
    internal void MoveTo(TaskQueueViewModel other)
    {
        foreach (var item in (QueuedTaskViewModel[])[.. Items])
        {
            other.Add(item.Task);
        }

        Items.Clear();
        Show();
    }

    /// <summary>Gets what the orchestrator has to know about the queue.</summary>
    /// <returns>The queue, or <see langword="null"/> when nothing has changed.</returns>
    internal TaskQueue? CreateChange()
    {
        var tasks = new QueuedTask[Items.Count];
        for (var index = 0; index < tasks.Length; index++)
        {
            tasks[index] = Items[index].Task;
        }

        var items = Array.ConvertAll(tasks, static task => task.Id);
        var isKnown = _told.HostId == thread.HostId && _told.TaskId == thread.TaskId ? _told.Items.AsSpan().SequenceEqual(items) : items.Length == 0;
        _told = (thread.HostId, thread.TaskId, items);
        return isKnown ? null : new(thread.TaskId, tasks);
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
