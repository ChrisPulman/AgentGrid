// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>A bounded thread snapshot.</summary>
/// <param name="Type">The response kind.</param>
/// <param name="Threads">The retained summaries.</param>
internal sealed record TaskThreadReply(string Type, TaskThreadItem[] Threads)
{
    /// <summary>Gets whether a summary, answer or event exceeded the output limits.</summary>
    public bool Truncated { get; init; }

    /// <summary>Gets the last replayed sequence.</summary>
    public uint Sequence { get; init; }

    /// <summary>Gets the bounded public answer.</summary>
    public string Answer { get; init; } = string.Empty;

    /// <summary>Gets retained public events.</summary>
    public TaskThreadEvent[] History { get; init; } = [];

    /// <summary>Gets current human questions retained by the host.</summary>
    public TaskThreadPending[] Pending { get; init; } = [];
}
