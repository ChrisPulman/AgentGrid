// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Resources;

/// <summary>Describes the host's current load.</summary>
/// <param name="CpuPercent">The smoothed processor load.</param>
/// <param name="TotalMemory">The physical memory in bytes.</param>
/// <param name="AvailableMemory">The free memory in bytes.</param>
internal readonly record struct HostLoad(
    double CpuPercent,
    long TotalMemory,
    long AvailableMemory)
{
    /// <summary>Gets the drive with the least room.</summary>
    public DiskSpace Disk { get; init; }
}
