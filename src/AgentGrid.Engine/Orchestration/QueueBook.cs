// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Keeps what comes after the tasks of this host, so that it survives a restart.</summary>
/// <param name="store">The node's folder.</param>
internal sealed class QueueBook(NodeStore store)
{
    /// <summary>Guards the queues.</summary>
    private readonly Lock _gate = new();

    /// <summary>What comes after each task.</summary>
    private readonly Dictionary<Guid, QueuedTask[]> _queues = store.LoadQueues();

    /// <summary>Gets what comes after a task.</summary>
    /// <param name="taskId">The task.</param>
    /// <returns>The queued tasks.</returns>
    internal QueuedTask[] Get(Guid taskId)
    {
        lock (_gate)
        {
            return _queues.GetValueOrDefault(taskId) ?? [];
        }
    }

    /// <summary>Keeps the queue of a task.</summary>
    /// <param name="state">The task.</param>
    internal void Keep(TaskState state)
    {
        lock (_gate)
        {
            var id = state.Request.TaskId;
            if (state.Queue.Length == 0 && !_queues.Remove(id))
            {
                return;
            }

            if (state.Queue.Length > 0)
            {
                _queues[id] = state.Queue;
            }

            Save();
        }
    }

    /// <summary>Forgets the queue of a task that is gone.</summary>
    /// <param name="taskId">The task.</param>
    internal void Forget(Guid taskId)
    {
        lock (_gate)
        {
            if (_queues.Remove(taskId))
            {
                Save();
            }
        }
    }

    /// <summary>Writes the queues.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Save()
    {
        try
        {
            store.SaveQueues(_queues);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A full disk must not end a task. The queue only would not survive a restart now.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }
}
