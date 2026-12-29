// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Resources;

namespace AgentGrid.Tests.Fakes;

/// <summary>Reports the same calm load all the time, so that a busy build server does not hold agents back.</summary>
/// <param name="freeGigabytes">The memory that is free.</param>
/// <param name="load">The processor load in percent.</param>
internal sealed class FakeSampler(int freeGigabytes = 16, int load = 0) : IHostSampler
{
    /// <summary>The bytes of a gigabyte.</summary>
    private const long Gigabyte = 1L << 30;

    /// <summary>The memory of the computer in gigabytes.</summary>
    private const int Total = 32;

    /// <summary>The time between two readings.</summary>
    private const int Step = 100;

    /// <summary>The size of the disk in gigabytes.</summary>
    private const int DiskSize = 1000;

    /// <summary>The number of readings.</summary>
    private int _readings;

    /// <summary>Gets a computer that has next to no memory and no processor time left.</summary>
    public static FakeSampler Exhausted => new(0, Step);

    /// <summary>Gets or sets the free disk space in gigabytes.</summary>
    public int FreeDisk { get; set; } = DiskSize - Step;

    /// <summary>Gets or sets the available memory in gigabytes.</summary>
    public int FreeGigabytes { get; set; } = freeGigabytes;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public (long Total, long Free) ReadDisk(string folder) => (DiskSize * Gigabyte, FreeDisk * Gigabyte);

    /// <inheritdoc/>
    public HostSample Read()
    {
        var reading = Interlocked.Increment(ref _readings);
        return new((long)reading * (Step - load), (long)reading * Step, Total * Gigabyte, FreeGigabytes * Gigabyte);
    }
}
