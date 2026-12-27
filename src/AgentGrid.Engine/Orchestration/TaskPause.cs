// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Signals a change of the user's pause request to the task's single orchestration loop.</summary>
internal sealed class TaskPause
{
    /// <summary>Serializes requests from reconnecting masters.</summary>
    private readonly Lock _gate = new();

    /// <summary>Completes when the user asks for a pause.</summary>
    private volatile TaskCompletionSource _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes when the current hold ends.</summary>
    private volatile TaskCompletionSource _resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the signal that wakes running work.</summary>
    internal Task Requested => _requested.Task;

    /// <summary>Gets the signal that wakes paused work.</summary>
    internal Task Resumed => _resumed.Task;

    /// <summary>Changes the requested state. Replayed commands are idempotent.</summary>
    /// <param name="paused">Whether to wait for the user.</param>
    internal void Set(bool paused)
    {
        lock (_gate)
        {
            if (paused == Requested.IsCompleted)
            {
                return;
            }

            if (paused)
            {
                _resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _requested.SetResult();
            }
            else
            {
                _requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _resumed.SetResult();
            }
        }
    }
}
