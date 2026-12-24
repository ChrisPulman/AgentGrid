// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Resources;

namespace AgentGrid.Tests;

/// <summary>Tests how a node protects its host.</summary>
internal sealed class ThrottleTests
{
    /// <summary>The bytes in a gibibyte.</summary>
    private const long Gibibyte = 1024L * 1024 * 1024;

    /// <summary>The processors of the pretend host.</summary>
    private const int Processors = 8;

    /// <summary>The memory of the pretend host.</summary>
    private const long TotalMemory = 64 * Gibibyte;

    /// <summary>The memory in the kernel text.</summary>
    private const long KernelMemory = 8000 * 1024;

    /// <summary>Allows eight agents of one gibibyte each, 80 percent CPU, and keeps two gibibytes free.</summary>
    private static readonly NodeLimits _limits = new(8, 80, 2048, 1024, PermissionLevel.Full);

    /// <summary>Limits that are partly stricter.</summary>
    private static readonly NodeLimits _other = new(20, 50, 4096, 512, PermissionLevel.ReadOnly);

    /// <summary>The stricter value of each limit.</summary>
    private static readonly NodeLimits _strictest = new(8, 50, 4096, 1024, PermissionLevel.ReadOnly);

    /// <summary>The first and second reading of a host that was busy for 75 of 100 ticks.</summary>
    private static readonly HostSample[] _samples = [new(100, 200, 10, 5), new(125, 300, 10, 4)];

    /// <summary>The load between the readings.</summary>
    private static readonly HostLoad _measured = new(75, 10, 4);

    /// <summary>The times in the kernel text.</summary>
    private static readonly (long Idle, long Total) _kernelTimes = (45, 126);

    /// <summary>Capacity follows the load.</summary>
    /// <param name="cpu">The CPU load.</param>
    /// <param name="freeGibibytes">The free memory.</param>
    /// <param name="running">The agents at work.</param>
    /// <param name="warming">The agents that just started.</param>
    /// <param name="capacity">The expected capacity.</param>
    /// <param name="pressure">The expected pressure.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0, 32, 0, 0, 7, HostPressure.ProcessorBound)]
    [Arguments(0, 32, 4, 0, 8, HostPressure.Calm)]
    [Arguments(0, 5, 0, 0, 3, HostPressure.MemoryBound)]
    [Arguments(0, 5, 2, 2, 3, HostPressure.MemoryBound)]
    [Arguments(90, 32, 3, 0, 3, HostPressure.ProcessorBound)]
    [Arguments(10, 0, 3, 0, 3, HostPressure.Critical)]
    internal async Task CapacityFollowsLoad(
        double cpu,
        int freeGibibytes,
        int running,
        int warming,
        int capacity,
        HostPressure pressure)
    {
        var plan = CapacityPlanner.Plan(new(cpu, TotalMemory, freeGibibytes * Gibibyte), _limits, running, warming, Processors);
        await Assert.That(plan).IsEqualTo(new(capacity, pressure));
    }

    /// <summary>The stricter of two limits applies.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StricterLimitsApply()
    {
        await Assert.That(_limits.Tighten(_other)).IsEqualTo(_strictest);
        await Assert.That(_other.Tighten(_limits)).IsEqualTo(_strictest);
    }

    /// <summary>The meter reports the share of busy time.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MeterReportsBusyShare()
    {
        var meter = new LoadMeter();
        _ = meter.Add(_samples[0]);
        var load = meter.Add(_samples[1]);
        await Assert.That(load).IsEqualTo(_measured);
    }

    /// <summary>The sampler of this machine gives sensible values.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostSamplerReadsThisMachine()
    {
        var sampler = HostSampler.Create();
        var sample = sampler.Read();
        (sampler as IDisposable)?.Dispose();
        await Assert.That(sample.TotalMemory).IsGreaterThan(Gibibyte);
        await Assert.That(sample.AvailableMemory).IsBetween(1, sample.TotalMemory);
        await Assert.That(sample.TotalTime).IsGreaterThanOrEqualTo(sample.IdleTime);
    }

    /// <summary>Linux kernel text is understood.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinuxTextIsParsed()
    {
        await Assert.That(LinuxHostSampler.ParseCpu("cpu  10 20 30 40 5 6 7 8 0 0\ncpu0 1 1 1 1\n"u8)).IsEqualTo(_kernelTimes);
        await Assert.That(LinuxHostSampler.ParseMemory("MemTotal:       16000 kB\nMemAvailable:    8000 kB\n"u8, "MemAvailable:"u8)).IsEqualTo(KernelMemory);
    }
}
