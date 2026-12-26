// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a node's load at one moment.</summary>
/// <param name="CpuPercent">The smoothed processor load.</param>
/// <param name="TotalMemory">The physical memory in bytes.</param>
/// <param name="AvailableMemory">The memory in bytes that is free to use.</param>
/// <param name="Running">The number of agents at work.</param>
/// <param name="Queued">The number of runs waiting for room.</param>
/// <param name="Capacity">The number of agents the host can carry now.</param>
/// <param name="Pressure">What limits the capacity.</param>
/// <param name="MaxAgents">The most agents that may run at once, however busy the host is, or zero when the host does not say.</param>
internal readonly record struct NodeStatus(
    double CpuPercent,
    long TotalMemory,
    long AvailableMemory,
    int Running,
    int Queued,
    int Capacity,
    HostPressure Pressure,
    int MaxAgents)
{
    /// <summary>Gets the drive with the least room.</summary>
    public DiskSpace Disk { get; init; }
}
