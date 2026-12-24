// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Resources;

/// <summary>Holds one reading of the host's processor counters and memory.</summary>
/// <param name="IdleTime">The time all processors have been idle, in any unit.</param>
/// <param name="TotalTime">The time all processors have existed, in the same unit.</param>
/// <param name="TotalMemory">The physical memory in bytes.</param>
/// <param name="AvailableMemory">The memory in bytes that can be used without swapping.</param>
internal readonly record struct HostSample(
    long IdleTime,
    long TotalTime,
    long TotalMemory,
    long AvailableMemory);
