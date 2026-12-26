// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Resources;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests what happens when a computer runs out of disk space.</summary>
internal sealed class DiskTests
{
    /// <summary>A plan with one sub-task for the first worker.</summary>
    private const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""";

    /// <summary>The name of the first host.</summary>
    private const string North = "North";

    /// <summary>The name of the second host.</summary>
    private const string South = "South";

    /// <summary>The lane of the second try.</summary>
    private const int SecondLane = 2;

    /// <summary>A lot of disk space in gigabytes.</summary>
    private const int Plenty = 900;

    /// <summary>The first host leads.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The second host helps.</summary>
    private static readonly int[] _second = [1];

    /// <summary>Both hosts may lead.</summary>
    private static readonly int[] _both = [0, 1];

    /// <summary>The state follows the free space, and a full disk needs some more room before it counts as usable.</summary>
    /// <param name="free">The free space in gigabytes, one value after the other.</param>
    /// <param name="expected">The state after the last one.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(new[] { 100 }, DiskState.Fine)]
    [Arguments(new[] { 9 }, DiskState.Low)]
    [Arguments(new[] { 1 }, DiskState.Full)]
    [Arguments(new[] { 2 }, DiskState.Low)]
    [Arguments(new[] { 1, 2 }, DiskState.Full)]
    [Arguments(new[] { 1, 3 }, DiskState.Low)]
    [Arguments(new[] { 1, 3, 2 }, DiskState.Low)]
    [Arguments(new[] { 1, 50 }, DiskState.Fine)]
    internal async Task StateFollowsTheSpace(int[] free, DiskState expected)
    {
        var sampler = new FakeSampler();
        var meter = new DiskMeter(sampler);
        var state = DiskState.Fine;
        foreach (var value in free)
        {
            sampler.FreeDisk = value;
            state = meter.Read([North]).State;
        }

        await Assert.That(state).IsEqualTo(expected);
        await Assert.That(meter.Read([string.Empty])).IsEqualTo(default);
    }

    /// <summary>The space comes from the real drive, and a folder that cannot be reached has none.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RealDrivesAreRead()
    {
        var real = HostSampler.Create();
        await Assert.That(real.ReadDisk(Path.GetTempPath()).Total).IsGreaterThan(0);
        await Assert.That(real.ReadDisk("\\\\nowhere\\share").Total).IsEqualTo(0);
    }

    /// <summary>A sub-task goes to another host, and the user can see why.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SubTaskMovesAway()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[1].Driver.IsStuck = true;
        var (master, observer) = (grid.Masters[0], grid.Masters[0].Observer);
        var task = grid.Start(Plan, _first, _second);
        await Wait.UntilAsync(() => observer.GetPhase(task, 1) == RunPhase.Running);

        grid.Nodes[1].Sampler.FreeDisk = 0;
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(observer.GetFailure(task, 1)).IsEqualTo(RunFailure.DiskFull);
        await Assert.That(observer.GetLane(task, SecondLane)!.Host).IsEqualTo(North);
        await Assert.That(observer.GetText(task)).Contains("South has no disk space left");
    }

    /// <summary>The next orchestrator leads the task when the computer of the first one is full.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LeaderMovesAway()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[0].Driver.IsStuck = true;
        var task = grid.Start(Plan, _both, _both);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);

        grid.Nodes[0].Sampler.FreeDisk = 0;
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == task));
        _ = grid.Masters[1].Link.AttachRun(task, 0);
        await grid.Masters[1].ReachAsync(task, RunPhase.Completed);
    }

    /// <summary>Without another host the task pauses, and goes on by itself when there is room again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TaskPausesAndGoesOn()
    {
        await using var grid = await TestGrid.StartAsync(North);
        var (master, node) = (grid.Masters[0], grid.Nodes[0]);
        node.Driver.IsStuck = true;
        var task = grid.Start("just answer", _first, []);
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);

        node.Sampler.FreeDisk = 0;
        await Wait.UntilAsync(() => master.Observer.GetPhase(task) == RunPhase.Queued && master.Observer.GetFailure(task) == RunFailure.DiskFull);
        await Assert.That(master.Observer.GetMessage(task)).Contains("paused");
        node.Driver.IsStuck = false;
        node.Sampler.FreeDisk = Plenty;
        await master.ReachAsync(task, RunPhase.Completed);
    }
}
