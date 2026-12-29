// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks how simultaneous plans share their eligible workers.</summary>
internal sealed class ParallelDispatchTests
{
    /// <summary>One task cannot reserve a second task's preferred idle host before its status refreshes.</summary>
    /// <returns>The authenticated two-plan check.</returns>
    [Test]
    internal async Task IndependentPlansSpreadAcrossAvailableHosts()
    {
        const int second = 2;
        await using var grid = await TestGrid.StartAsync("Leader", "East", "West");
        grid.Nodes[1].Driver.IsStuck = true;
        grid.Nodes[second].Driver.IsStuck = true;
        const string plan = FakeDriver.PlanMark + """{"tasks":[{"id":"review","prompt":"Inspect the project."}]}""";
        var master = grid.Masters[0];
        var firstTask = grid.Start(plan, [0], [1, second]);
        var secondTask = grid.Start(plan, [0], [1, second]);
        try
        {
            await Wait.UntilAsync(() => master.Observer.GetPhase(firstTask, 1) == RunPhase.Running && master.Observer.GetPhase(secondTask, 1) == RunPhase.Running);
            var first = master.Observer.GetLane(firstTask, 1)!;
            var other = master.Observer.GetLane(secondTask, 1)!;
            await Assert.That(first.WorkerHostId).IsNotEqualTo(other.WorkerHostId);
            await Assert.That(grid.Nodes[1].Driver.Requests.Count).IsEqualTo(1);
            await Assert.That(grid.Nodes[second].Driver.Requests.Count).IsEqualTo(1);
            master.Link.CancelRun(firstTask);
            await master.ReachAsync(firstTask, RunPhase.Cancelled);
            await Assert.That(master.Observer.GetPhase(secondTask, 1)).IsEqualTo(RunPhase.Running);
        }
        finally
        {
            master.Link.CancelRun(firstTask);
            master.Link.CancelRun(secondTask);
        }
    }

    /// <summary>A saturated leader waits past the telemetry grace and runs once capacity returns.</summary>
    /// <returns>The queue and completion checks.</returns>
    [Test]
    internal async Task QueuedLeaderDoesNotSpendTelemetryGrace()
    {
        const int turns = 2;
        const int grace = 1;
        const int threshold = 1000;
        await using var grid = await TestGrid.StartAsync("Shared leader");
        var master = grid.Masters[0];
        var driver = grid.Nodes[0].Driver;
        await Wait.UntilAsync(() => master.Limits is not null);
        var limits = master.Limits! with { MaxAgents = 1 };
        master.Link.SetLimits(limits);
        await Wait.UntilAsync(() => master.Limits == limits);
        driver.IsStuck = true;
        var first = grid.Start("Hold the only slot", [0], []);
        await Wait.UntilAsync(() => driver.Requests.Count == 1);
        var next = grid.Create("Waiting turn", [0], []) with { Budget = new() { PauseTokens = threshold, TelemetryTimeoutSeconds = grace } };
        _ = master.Link.StartTask(next);
        await Wait.UntilAsync(() => master.Status.Queued == 1);
        await Task.Delay(TimeSpan.FromSeconds(grace + 1));
        await Assert.That(driver.Requests.Count).IsEqualTo(1);
        await Assert.That(master.Observer.GetPhase(next.TaskId)).IsEqualTo(RunPhase.Queued);
        driver.IsStuck = false;
        master.Link.CancelRun(first);
        await master.ReachAsync(next.TaskId, RunPhase.Completed);
        await Assert.That(driver.Requests.Count).IsEqualTo(turns);
    }

    /// <summary>Copying project data reserves a slot, then a reported run counts once.</summary>
    /// <returns>The reservation checks.</returns>
    [Test]
    internal async Task ReservationsIncludePreparationAndReleaseOnCancellation()
    {
        const int capacity = 2;
        var pool = new WorkerPool();
        var worker = new NodeProfile(Guid.NewGuid(), "local", "Dev", string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, string.Empty);
        var status = new NodeStatus(0, 0, 0, 1, 0, capacity, HostPressure.Calm, capacity);
        NodeProfile? Choose() => pool.Load(worker, status).Occupied < capacity ? worker : null;
        using (var slot = pool.Reserve(Choose)!)
        {
            await Assert.That(pool.Load(worker, status).Occupied).IsEqualTo(capacity);
            await Assert.That(pool.Reserve(Choose)).IsNull();
            await Assert.That(pool.Load(worker with { InstallationId = "another" }, status).Assigned).IsEqualTo(0);
            slot.Submitted();
            await Assert.That(pool.Load(worker, status).Occupied).IsEqualTo(1);
        }

        await Assert.That(pool.Load(worker, default).Occupied).IsEqualTo(0);
    }
}
