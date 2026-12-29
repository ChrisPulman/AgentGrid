// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Settings;

/// <summary>States how patient an orchestrator is before it gives work to another node.</summary>
internal sealed record OrchestratorOptions
{
    /// <summary>Gets how long a node may be unreachable before its work goes to another node.</summary>
    public int UnreachableSeconds { get; init; } = 60;

    /// <summary>Gets how long an agent may report nothing before its work goes to another node.</summary>
    public int SilentSeconds { get; init; } = 900;

    /// <summary>Gets how long to wait for a better tool match or for a disconnected queued worker to reconnect.</summary>
    public int QueuedSeconds { get; init; } = 60;

    /// <summary>Gets how long the leading host may be unreachable before the next orchestrator takes over.</summary>
    public int TakeoverSeconds { get; init; } = 60;

    /// <summary>Gets the most times an orchestrator may hand out work for one task.</summary>
    public int MaxRounds { get; init; } = 20;
}
