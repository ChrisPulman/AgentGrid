// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Holds everything another orchestrator needs to continue a task.</summary>
internal sealed class TaskState
{
    /// <summary>Gets the task.</summary>
    public required TaskRequest Request { get; init; }

    /// <summary>Gets or sets how often the task has changed hands.</summary>
    public int Epoch { get; set; }

    /// <summary>Gets or sets which of the orchestrators leads the task.</summary>
    public int Active { get; set; }

    /// <summary>Gets or sets a value indicating whether the task has ended.</summary>
    public bool IsFinished { get; set; }

    /// <summary>Gets or sets the leader's conversation, or an empty string.</summary>
    public string Session { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the leader's conversation contains the task.</summary>
    public bool IsBriefed { get; set; }

    /// <summary>Gets or sets how often work was handed out.</summary>
    public int Rounds { get; set; }

    /// <summary>Gets or sets something the leader must know next, or an empty string.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets the sub-tasks in the order they were planned.</summary>
    public List<SubTaskState> SubTasks { get; init; } = [];

    /// <summary>Gets the node that leads the task.</summary>
    [JsonIgnore]
    public NodeProfile Leader => Request.Orchestrators[Active];

    /// <summary>Gives the task to another orchestrator.</summary>
    /// <param name="orchestrator">Which orchestrator.</param>
    internal void SwitchTo(int orchestrator)
    {
        Active = orchestrator;
        Session = string.Empty;
        IsBriefed = false;
    }

    /// <summary>Finds a sub-task of the newest plan first.</summary>
    /// <param name="id">The orchestrator's name for it.</param>
    /// <returns>The sub-task, or <see langword="null"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal SubTaskState? Find(string id) => SubTasks.FindLast(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lists the workers. The leader comes last, because it only helps when no other node can.</summary>
    /// <returns>The workers.</returns>
    internal List<NodeProfile> ListWorkers()
    {
        var workers = new List<NodeProfile>(Request.Workers.Length + 1);
        foreach (var worker in Request.Workers)
        {
            if (!worker.IsSameNode(Leader))
            {
                workers.Add(worker);
            }
        }

        workers.Add(Leader);
        return workers;
    }
}
