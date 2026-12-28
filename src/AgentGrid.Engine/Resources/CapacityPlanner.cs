// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Resources;

/// <summary>Decides how many agents a host can carry right now.</summary>
internal static class CapacityPlanner
{
    /// <summary>The bytes in a mebibyte.</summary>
    private const long Mebibyte = 1024 * 1024;

    /// <summary>The highest percentage.</summary>
    private const double Full = 100;

    /// <summary>The share of the reserved memory below which the host is in trouble.</summary>
    private const int CriticalShare = 2;

    /// <summary>Plans the capacity. Agents that already run are never counted out, only new ones are held back.</summary>
    /// <param name="load">The current load.</param>
    /// <param name="limits">The limits to keep to.</param>
    /// <param name="running">The number of agents at work.</param>
    /// <param name="warming">How many of those started too recently for their use to show in the load.</param>
    /// <param name="processors">The number of processors.</param>
    /// <returns>The plan.</returns>
    internal static CapacityPlan Plan(
        in HostLoad load,
        NodeLimits limits,
        int running,
        int warming,
        int processors)
    {
        var reserve = limits.ReserveMemoryMegabytes * Mebibyte;
        if (load.AvailableMemory < reserve / CriticalShare)
        {
            return new(running, HostPressure.Critical);
        }

        // Every warming agent may still claim its full share, so its share is treated as already spent.
        var slots = (load.AvailableMemory - reserve) / (limits.AgentMemoryMegabytes * Mebibyte);
        var byMemory = running + (int)Math.Clamp(slots - warming, 0L, Math.Max(0, limits.MaxAgents - running));

        var idleProcessors = (limits.MaxCpuPercent - load.CpuPercent) / Full * processors;
        var byProcessor = running + Math.Max(0, (int)Math.Ceiling(idleProcessors) - warming);

        var capacity = Math.Min(limits.MaxAgents, Math.Min(byMemory, byProcessor));
        capacity = Math.Max(capacity, running);
        if (capacity >= limits.MaxAgents)
        {
            return new(capacity, HostPressure.Calm);
        }

        return new(capacity, byMemory <= byProcessor ? HostPressure.MemoryBound : HostPressure.ProcessorBound);
    }
}
