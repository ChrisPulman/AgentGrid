// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Carries everything a node needs to run one agent turn.</summary>
/// <param name="RunId">The run identifier, chosen by the master.</param>
/// <param name="InstallationId">The installed agent to use.</param>
/// <param name="AgentName">The master's name for the agent.</param>
/// <param name="Model">The model, or an empty string for the agent's own default.</param>
/// <param name="Effort">The reasoning effort, or an empty string for the agent's own default.</param>
/// <param name="Permission">The access the agent is given.</param>
/// <param name="WorkingDirectory">The folder on the node to work in, or an empty string for its default.</param>
/// <param name="Instructions">Extra standing instructions for this run.</param>
/// <param name="Prompt">The task.</param>
/// <param name="SessionId">The conversation to continue, or an empty string to start one.</param>
/// <param name="TaskId">The task this run belongs to.</param>
/// <param name="Epoch">How often that task has changed hands.</param>
internal sealed record RunRequest(
    Guid RunId,
    string InstallationId,
    string AgentName,
    string Model,
    string Effort,
    PermissionLevel Permission,
    string WorkingDirectory,
    string Instructions,
    string Prompt,
    string SessionId,
    Guid TaskId,
    int Epoch)
{
    /// <summary>Gets the optional emulator selection scoped to its execution host.</summary>
    public TaskDevice? Device { get; init; }

    /// <summary>Gets the latest safe start after allowing for expected work in the assigned availability window.</summary>
    public DateTimeOffset? StartByUtc { get; init; }

    /// <summary>Gets the explicitly selected provider command, without its leading slash.</summary>
    public string ProviderCommand { get; init; } = string.Empty;

    /// <summary>Gets the authority attached by the leader, never chosen by a provider.</summary>
    public MemoryBinding MemoryBinding { get; init; }

    /// <summary>Gets whether the orchestrator provides task-scoped ReactiveMemory.</summary>
    public bool SharedMemory { get; init; }

    /// <summary>Gets whether this task permits memory context to leave the grid for hosted jobs.</summary>
    public bool AllowCloudMemory { get; init; }

    /// <summary>Gets the host at which the user sits. A busy host does not hold back the work of its own user.</summary>
    public Guid MasterHostId { get; init; }

    /// <summary>Gets a value indicating whether the agent plans and runs a whole workflow of agents for a big task.</summary>
    public bool IsUltracode { get; init; }

    /// <summary>Gets the project, or an empty identifier when the agent works in <see cref="WorkingDirectory"/> itself.</summary>
    public Guid ProjectId { get; init; }

    /// <summary>Gets the project for host-approved tools, including runs without a checkout.</summary>
    public Guid ToolProjectId { get; init; }

    /// <summary>Gets the state of the project that the agent gets a copy of.</summary>
    public string Commit { get; init; } = string.Empty;

    /// <summary>Gets the files that belong to the prompt.</summary>
    public Attachment[] Attachments { get; init; } = [];

    /// <summary>Gets where the attached files are on this host. The host sets it when the run starts.</summary>
    public string[] Files { get; init; } = [];

    /// <summary>Gets node-owner-approved local plugin folders. These never cross the wire.</summary>
    internal string[] BundleDirectories { get; init; } = [];

    /// <summary>Gets the approved per-turn MCP routes minted on this node only.</summary>
    internal IReadOnlyDictionary<string, string> SharedServers { get; init; } = System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Gets the local, per-process MCP route. Never sent to another node.</summary>
    internal string MemoryEndpoint { get; init; } = string.Empty;
}
