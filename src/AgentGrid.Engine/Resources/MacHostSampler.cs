// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;

namespace AgentGrid.Engine.Resources;

/// <summary>Reads the load of a macOS host from the Mach kernel.</summary>
[SupportedOSPlatform("macos")]
internal sealed class MacHostSampler : IHostSampler
{
    /// <summary>Asks for processor ticks.</summary>
    private const int CpuLoadInfo = 3;

    /// <summary>Asks for memory pages.</summary>
    private const int VmInfo64 = 4;

    /// <summary>The counters in the processor answer: user, system, idle and nice.</summary>
    private const int CpuCounters = 4;

    /// <summary>The position of the idle counter.</summary>
    private const int IdleCounter = 2;

    /// <summary>Enough room for the memory answer.</summary>
    private const int MemoryCounters = 64;

    /// <summary>The position of the inactive page count.</summary>
    private const int InactivePages = 2;

    /// <summary>The position of the purgeable page count.</summary>
    private const int PurgeablePages = 22;

    /// <summary>The port that identifies this host.</summary>
    private readonly uint _host = NativeMethods.GetHost();

    /// <summary>The physical memory, which never changes.</summary>
    private readonly long _totalMemory = ReadTotalMemory();

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The kernel did not return the counters.</exception>
    public HostSample Read()
    {
        Span<uint> cpu = stackalloc uint[CpuCounters];
        Span<uint> memory = stackalloc uint[MemoryCounters];
        var cpuCount = (uint)cpu.Length;
        var memoryCount = (uint)memory.Length;
        if (NativeMethods.ReadStatistics(_host, CpuLoadInfo, ref cpu[0], ref cpuCount) != 0
            || NativeMethods.ReadStatistics64(_host, VmInfo64, ref memory[0], ref memoryCount) != 0)
        {
            throw new InvalidOperationException("macOS did not return the host statistics.");
        }

        var total = 0L;
        foreach (var ticks in cpu)
        {
            total += ticks;
        }

        var pages = (long)memory[0] + memory[InactivePages] + memory[PurgeablePages];
        return new(cpu[IdleCounter], total, _totalMemory, pages * Environment.SystemPageSize);
    }

    /// <summary>Reads the size of the physical memory.</summary>
    /// <returns>The size in bytes.</returns>
    private static long ReadTotalMemory()
    {
        var size = (nuint)sizeof(long);
        return NativeMethods.ReadSetting("hw.memsize", out var value, ref size, 0, 0) == 0 ? value : 0;
    }
}
