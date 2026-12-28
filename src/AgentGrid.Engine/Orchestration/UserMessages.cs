// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Holds what the user has written while a task works, until its orchestrator can read it.</summary>
internal sealed class UserMessages
{
    /// <summary>Protects the messages.</summary>
    private readonly Lock _gate = new();

    /// <summary>Ends with the next message.</summary>
    private TaskCompletionSource _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whether the task has ended.</summary>
    private bool _isClosed;

    /// <summary>Gets the messages that wait. The array itself never changes, so it can be saved at any time.</summary>
    public string[] Waiting { get; private set; } = [];

    /// <summary>Gets a task that ends with the next message.</summary>
    public Task Next
    {
        get
        {
            lock (_gate)
            {
                return _arrival.Task;
            }
        }
    }

    /// <summary>Gets a task that ends as soon as a message waits.</summary>
    public Task Arrival
    {
        get
        {
            lock (_gate)
            {
                return Waiting.Length > 0 ? Task.CompletedTask : _arrival.Task;
            }
        }
    }

    /// <summary>Adds a message.</summary>
    /// <param name="text">What the user has written.</param>
    /// <param name="acknowledge">Records acceptance before the runner can consume the message and finish.</param>
    /// <returns>Whether the task still reads it.</returns>
    internal bool Add(string text, Action? acknowledge = null)
    {
        lock (_gate)
        {
            if (_isClosed)
            {
                return false;
            }

            acknowledge?.Invoke();
            Waiting = [.. Waiting, text];
            _ = _arrival.TrySetResult();
            _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>Takes back the messages of a task that goes on after a restart.</summary>
    /// <param name="texts">The messages.</param>
    internal void Restore(string[] texts)
    {
        foreach (var text in texts)
        {
            _ = Add(text);
        }
    }

    /// <summary>Takes all messages.</summary>
    /// <returns>The messages in their order.</returns>
    internal string[] Take()
    {
        lock (_gate)
        {
            var taken = Waiting;
            Waiting = [];
            return taken;
        }
    }

    /// <summary>Ends the task for messages, unless one still waits.</summary>
    /// <returns>Whether the task can end.</returns>
    internal bool TryClose()
    {
        lock (_gate)
        {
            _isClosed = Waiting.Length == 0;
            return _isClosed;
        }
    }
}
