// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Settings;

/// <summary>Chooses limits that suit the host.</summary>
internal static class DefaultLimits
{
    /// <summary>The processors set aside for each agent.</summary>
    private const int ProcessorsPerAgent = 2;

    /// <summary>The fewest agents to allow.</summary>
    private const int FewestAgents = 2;

    /// <summary>The most agents to allow.</summary>
    private const int MostAgents = 16;

    /// <summary>The processor load above which nothing new starts.</summary>
    private const int CpuPercent = 85;

    /// <summary>The least memory to keep free.</summary>
    private const int LeastReserve = 1024;

    /// <summary>The share of memory to keep free.</summary>
    private const int ReserveShare = 10;

    /// <summary>The memory set aside for each agent. Claude and Codex settle near half of this without their tools.</summary>
    private const int AgentMemory = 768;

    /// <summary>The bytes in a mebibyte.</summary>
    private const long Mebibyte = 1024 * 1024;

    /// <summary>Creates the limits.</summary>
    /// <param name="processors">The number of processors.</param>
    /// <param name="memory">The physical memory in bytes.</param>
    /// <returns>The limits.</returns>
    internal static NodeLimits Create(int processors, long memory) => new(
        Math.Clamp(processors / ProcessorsPerAgent, FewestAgents, MostAgents),
        CpuPercent,
        Math.Max(LeastReserve, (int)(memory / Mebibyte / ReserveShare)),
        AgentMemory,
        PermissionLevel.AutoEdit);
}
