// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is a task this host leads or has led.</summary>
/// <param name="state">The task.</param>
internal sealed class ActiveTask(TaskState state) : IDisposable
{
    /// <summary>Stops the work.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Gets the task.</summary>
    public TaskState State => state;

    /// <summary>Gets the recorded events.</summary>
    public RunLog Log { get; } = new(state.Request.TaskId);

    /// <summary>Gets or sets the last encoded state.</summary>
    public ReadOnlyMemory<byte> Checkpoint { get; set; }

    /// <summary>Gets or sets the work, or <see langword="null"/> before it starts.</summary>
    public Task? Work { get; set; }

    /// <summary>Gets a value indicating whether the work has ended.</summary>
    public bool IsDone => Work?.IsCompleted == true;

    /// <summary>Gets why the work was stopped.</summary>
    public TaskEnd End { get; private set; }

    /// <summary>Gets the token that stops the work.</summary>
    public CancellationToken Stopping => _stop.Token;

    /// <inheritdoc/>
    public void Dispose()
    {
        Log.Dispose();
        _stop.Dispose();
    }

    /// <summary>Stops the work.</summary>
    /// <param name="reason">Why.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void Stop(TaskEnd reason)
    {
        if (End != TaskEnd.None)
        {
            return;
        }

        End = reason;
        _ = _stop.CancelAsync();
    }
}
