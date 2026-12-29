// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is something the user wants done after a task.</summary>
/// <param name="TaskId">The task that comes before it.</param>
/// <param name="Prompt">What the user asks for.</param>
internal sealed record QueuedTask(Guid TaskId, string Prompt)
{
    /// <summary>Gets the optional emulator selection scoped to its execution host.</summary>
    public TaskDevice? Device { get; init; }

    /// <summary>Gets whether this follow-up uses the task's memory.</summary>
    public bool SharedMemory { get; init; }

    /// <summary>Gets whether the user permits cloud jobs to receive shared context.</summary>
    public bool AllowCloudMemory { get; init; }

    /// <summary>Gets the limits for the next task.</summary>
    public TaskBudget? Budget { get; init; }

    /// <summary>Gets its identity, which the task that carries it out names as its order.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Gets a value indicating whether the grid goes on until the goal is reached.</summary>
    public bool IsGoal { get; init; }

    /// <summary>Gets the files, which the hosts already have.</summary>
    public Attachment[] Files { get; init; } = [];

    /// <summary>Gets the skills and MCP servers to use.</summary>
    public string[] Tools { get; init; } = [];
}
