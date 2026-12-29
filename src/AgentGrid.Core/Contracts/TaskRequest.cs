// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Asks an orchestrator to complete a task.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Prompt">What the user wants.</param>
/// <param name="Orchestrators">The nodes that may lead the task. The next one takes over when one is lost.</param>
/// <param name="Workers">The nodes that may get sub-tasks.</param>
/// <param name="SessionId">The conversation of the first orchestrator to continue, or an empty string.</param>
/// <param name="History">What was said before, for an orchestrator that does not know the conversation.</param>
internal sealed record TaskRequest(
    Guid TaskId,
    string Prompt,
    NodeProfile[] Orchestrators,
    NodeProfile[] Workers,
    string SessionId,
    string History)
{
    /// <summary>Gets the optional emulator selection scoped to its execution host.</summary>
    public TaskDevice? Device { get; init; }

    /// <summary>Gets the service identity assigned only by the local bot registry.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Guid BotId { get; init; }

    /// <summary>Gets the session grant under which a Master launches this external task.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Guid ExternalClient { get; init; }

    /// <summary>Gets the explicitly selected provider command, without its leading slash.</summary>
    public string ProviderCommand { get; init; } = string.Empty;

    /// <summary>Gets whether this task uses shared memory on its selected leader.</summary>
    public bool SharedMemory { get; init; }

    /// <summary>Gets the binding assigned by the leader. Master submissions cannot select a core.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public MemoryBinding MemoryBinding { get; init; }

    /// <summary>Gets whether the user has approved passing shared context to cloud jobs.</summary>
    public bool AllowCloudMemory { get; init; }

    /// <summary>Gets the limits for all work belonging to this task.</summary>
    public TaskBudget? Budget { get; init; }

    /// <summary>Gets the host at which the user sits, or an empty identifier when that is not known.</summary>
    public Guid MasterHostId { get; init; }

    /// <summary>Gets the project, or <see langword="null"/> when the task is not about one.</summary>
    public ProjectInfo? Project { get; init; }

    /// <summary>Gets the files that belong to the prompt.</summary>
    public Attachment[] Attachments { get; init; } = [];

    /// <summary>Gets a value indicating whether the prompt is a goal: the orchestrator goes on until it is reached.</summary>
    public bool IsGoal { get; init; }

    /// <summary>Gets the skills and MCP servers the user wants to be used where they exist.</summary>
    public string[] Tools { get; init; } = [];

    /// <summary>Gets the task whose conversation this one goes on with, or an empty identifier.</summary>
    public Guid PreviousId { get; init; }

    /// <summary>Gets the source turn of an independent branch, without continuing its queue or session.</summary>
    public Guid BranchSourceId { get; init; }

    /// <summary>Gets the queued or scheduled task that this one carries out, or an empty identifier.</summary>
    public Guid OrderId { get; init; }
}
