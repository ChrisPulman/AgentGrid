// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is one sub-task as an orchestrator writes it.</summary>
/// <param name="Id">A short name.</param>
/// <param name="Title">What it is about.</param>
/// <param name="Prompt">The full instructions.</param>
/// <param name="Node">The label of a node, or nothing for any.</param>
/// <param name="After">The sub-tasks that must finish first.</param>
/// <param name="Tools">The skills and MCP servers it should use.</param>
internal sealed record PlannedTask(
    string? Id,
    string? Title,
    string? Prompt,
    string? Node,
    string[]? After,
    string[]? Tools)
{
    /// <summary>Gets the expected duration including setup and verification.</summary>
    public int EstimatedMinutes { get; init; }

    /// <summary>Gets a value indicating whether the orchestrator considers a cheaper model suitable for this step.</summary>
    public bool UseLowerCostModel { get; init; }
}
