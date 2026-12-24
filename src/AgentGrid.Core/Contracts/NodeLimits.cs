// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes the ceilings a node keeps to.</summary>
/// <param name="MaxAgents">The most agents that may run at once.</param>
/// <param name="MaxCpuPercent">The processor load above which nothing new starts.</param>
/// <param name="ReserveMemoryMegabytes">The memory that always stays free for the host.</param>
/// <param name="AgentMemoryMegabytes">The memory set aside for each agent.</param>
/// <param name="MaxPermission">The most access a master may ask for.</param>
internal sealed record NodeLimits(
    int MaxAgents,
    int MaxCpuPercent,
    int ReserveMemoryMegabytes,
    int AgentMemoryMegabytes,
    PermissionLevel MaxPermission)
{
    /// <summary>The highest processor percentage.</summary>
    private const int FullLoad = 100;

    /// <summary>Combines two sets of limits, keeping the stricter value of each.</summary>
    /// <param name="other">The limits to combine with.</param>
    /// <returns>Limits that satisfy both sets.</returns>
    internal NodeLimits Tighten(NodeLimits other) => new(
        Math.Max(1, Math.Min(MaxAgents, other.MaxAgents)),
        Math.Clamp(Math.Min(MaxCpuPercent, other.MaxCpuPercent), 1, FullLoad),
        Math.Max(0, Math.Max(ReserveMemoryMegabytes, other.ReserveMemoryMegabytes)),
        Math.Max(1, Math.Max(AgentMemoryMegabytes, other.AgentMemoryMegabytes)),
        MaxPermission < other.MaxPermission ? MaxPermission : other.MaxPermission);
}
