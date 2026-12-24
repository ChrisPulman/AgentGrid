// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Holds one sub-task of a plan.</summary>
internal sealed class SubTaskState
{
    /// <summary>Gets the orchestrator's name for the sub-task.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets a short title.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets the instructions.</summary>
    public string Prompt { get; init; } = string.Empty;

    /// <summary>Gets the node the orchestrator asked for, or <see langword="null"/> for any.</summary>
    public NodeProfile? Preferred { get; init; }

    /// <summary>Gets the sub-tasks that must finish first.</summary>
    public string[] After { get; init; } = [];

    /// <summary>Gets the skills and MCP servers the node should use where it has them.</summary>
    public string[] Tools { get; init; } = [];

    /// <summary>Gets or sets the state of the project the node started from.</summary>
    public string Commit { get; set; } = string.Empty;

    /// <summary>Gets or sets how far the sub-task is.</summary>
    public SubTaskPhase Phase { get; set; }

    /// <summary>Gets or sets the node that works on it or finished it.</summary>
    public NodeProfile? Worker { get; set; }

    /// <summary>Gets or sets the run on that node.</summary>
    public Guid RunId { get; set; }

    /// <summary>Gets or sets how often an agent has failed at it.</summary>
    public int Failures { get; set; }

    /// <summary>Gets the nodes that failed at it.</summary>
    public List<NodeProfile> Excluded { get; init; } = [];

    /// <summary>Gets or sets the answer, or why it failed.</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the orchestrator has seen the result.</summary>
    public bool IsReported { get; set; }

    /// <summary>Gets or sets when it could first start, or <see langword="null"/> while it cannot.</summary>
    [JsonIgnore]
    public long? OpenSince { get; set; }

    /// <summary>Gets a value indicating whether nothing more will happen to it.</summary>
    [JsonIgnore]
    public bool IsClosed => Phase is SubTaskPhase.Done or SubTaskPhase.Failed;
}
