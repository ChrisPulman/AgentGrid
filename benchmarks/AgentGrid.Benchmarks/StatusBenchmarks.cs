// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Resources;
using BenchmarkDotNet.Attributes;

namespace AgentGrid.Benchmarks;

/// <summary>Measures the throttle, which runs once a second for as long as a node is up.</summary>
[MemoryDiagnoser]
public class StatusBenchmarks
{
    /// <summary>The memory of the pretend host.</summary>
    private const long TotalMemory = 64L << 30;

    /// <summary>The free memory of the pretend host.</summary>
    private const long FreeMemory = 20L << 30;

    /// <summary>The processors of the pretend host.</summary>
    private const int Processors = 16;

    /// <summary>The load of the processors.</summary>
    private const double Load = 35;

    /// <summary>The limits of the pretend host.</summary>
    private static readonly NodeLimits _limits = new(8, 80, 2048, 1024, PermissionLevel.Full);

    /// <summary>Decides how many agents may run.</summary>
    /// <returns>The number of agents.</returns>
    [Benchmark]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int PlanCapacity() => CapacityPlanner.Plan(new(Load, TotalMemory, FreeMemory), _limits, 1, 1, Processors).Capacity;
}
