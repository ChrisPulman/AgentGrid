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
    /// <summary>Gets or sets the task.</summary>
    public required TaskRequest Request { get; set; }

    /// <summary>Gets or sets how often the task has changed hands.</summary>
    public int Epoch { get; set; }

    /// <summary>Gets or sets which of the orchestrators leads the task.</summary>
    public int Active { get; set; }

    /// <summary>Gets or sets a value indicating whether the task has ended.</summary>
    public bool IsFinished { get; set; }

    /// <summary>Gets or sets how the task ended.</summary>
    public PhaseChange End { get; set; }

    /// <summary>Gets or sets the answer of a finished task. Only its own host keeps it.</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>Gets or sets the leader's conversation, or an empty string.</summary>
    public string Session { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the leader's conversation contains the task.</summary>
    public bool IsBriefed { get; set; }

    /// <summary>Gets or sets how often work was handed out.</summary>
    public int Rounds { get; set; }

    /// <summary>Gets or sets how often the leader was told to go on with a goal.</summary>
    public int Turns { get; set; }

    /// <summary>Gets or sets something the leader must know next, or an empty string.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets what the orchestrators have taken so far. The next one adds to it.</summary>
    public RunTotals Totals { get; set; }

    /// <summary>Gets the sub-tasks in the order they were planned.</summary>
    public List<SubTaskState> SubTasks { get; init; } = [];

    /// <summary>Gets the questions that the user has not answered yet.</summary>
    public List<AgentQuestion> Questions
    {
        get;

        // A task of an older version has none.
        init => field = value ?? [];
    } = [];

    /// <summary>Gets the node that leads the task.</summary>
    [JsonIgnore]
    public UserMessages Messages { get; } = new();

    /// <summary>Gets the messages of the user that wait, so that they survive a restart.</summary>
    public string[] WaitingMessages
    {
        get => Messages.Waiting;
        init => Messages.Restore(value ?? []);
    }

    /// <summary>Gets the node that leads now.</summary>
    [JsonIgnore]
    public NodeProfile Leader => Request.Orchestrators[Active];

    /// <summary>Gets the folder of the project on the orchestrator's host, or an empty string.</summary>
    [JsonIgnore]
    public string ProjectFolder => Request.Project?.FindFolder(Leader.HostId) ?? string.Empty;

    /// <summary>Finds the folder a node works in: the project if its host has it, or the node's own folder.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The folder.</returns>
    internal string FindFolder(NodeProfile node) => Request.Project?.FindFolder(node.HostId) is { Length: > 0 } folder ? folder : node.WorkingDirectory;

    /// <summary>Checks whether a node can be the orchestrator. It needs the project on its host.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it can.</returns>
    internal bool CanLead(NodeProfile node) => Request.Project is not { } project || project.FindFolder(node.HostId).Length > 0;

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
