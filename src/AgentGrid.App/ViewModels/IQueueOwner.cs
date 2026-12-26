// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Does what the user chooses for a queue.</summary>
internal interface IQueueOwner
{
    /// <summary>Saves all queues.</summary>
    void SaveQueues();

    /// <summary>Starts the next task of a queue when nothing speaks against it.</summary>
    /// <param name="thread">The conversation.</param>
    void Advance(ThreadViewModel thread);

    /// <summary>Gives a text to the task that runs now, and takes it out of the queue when the task has it.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="item">The entry of the queue.</param>
    void Steer(ThreadViewModel thread, QueuedTaskViewModel item);

    /// <summary>Puts a text back into the box, unless the user has begun something else there.</summary>
    /// <param name="item">The entry of the queue.</param>
    /// <returns>Whether it is in the box.</returns>
    bool TryEdit(QueuedTaskViewModel item);
}
