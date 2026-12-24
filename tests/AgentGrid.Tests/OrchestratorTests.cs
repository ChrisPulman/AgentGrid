// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests orchestrators with several real hosts, fake agents and a network that can be cut.</summary>
internal sealed class OrchestratorTests
{
    /// <summary>A plan with two independent sub-tasks and one that needs both.</summary>
    private const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","prompt":"alpha"},{"id":"b","prompt":"beta"},{"id":"c","after":["a","b"],"prompt":"gamma"}]}""";

    /// <summary>A plan with one sub-task for the first worker.</summary>
    private const string SinglePlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""";

    /// <summary>A plan whose sub-task asks for approval.</summary>
    private const string QuestionPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"ask"}]}""";

    /// <summary>A plan whose sub-task never ends.</summary>
    private const string EndlessPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","prompt":"wait"}]}""";

    /// <summary>The name of the first host.</summary>
    private const string North = "North";

    /// <summary>The name of the second host.</summary>
    private const string South = "South";

    /// <summary>Shows that the orchestrator has seen the last sub-task of the plan.</summary>
    private const string LastResult = "# Result of c";

    /// <summary>The lane of the second sub-task, or of the second try.</summary>
    private const int SecondLane = 2;

    /// <summary>The first host leads.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The second host helps.</summary>
    private static readonly int[] _second = [1];

    /// <summary>Both hosts may lead.</summary>
    private static readonly int[] _both = [0, 1];

    /// <summary>Sub-tasks go to another host, build on each other, and their results reach the orchestrator.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkIsSharedWithAnotherHost()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(Plan, _first, _second);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetText(task)).Contains("FINAL").And.Contains(LastResult);
        await Assert.That(observer.GetText(task, 1)).IsEqualTo("alpha");
        await Assert.That(observer.GetLane(task, 1)!.Host).IsEqualTo(South);
        await Assert.That(grid.Nodes[1].Driver.Requests.ToArray()[^1].Prompt).Contains("gamma").And.Contains("beta");
    }

    /// <summary>An orchestrator without other nodes does everything itself.</summary>
    /// <param name="prompt">The task.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("just answer")]
    [Arguments(Plan)]
    internal async Task OrchestratorWorksAlone(string prompt)
    {
        await using var grid = await TestGrid.StartAsync(North);

        var task = grid.Start(prompt, _first, []);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(grid.Masters[0].Observer.GetText(task)).Contains(prompt == Plan ? LastResult : prompt);
    }

    /// <summary>A node that is out of usage loses its sub-task to another one, and the orchestrator is told.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsageLimitMovesTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[1].Driver.Failure = RunFailure.UsageLimit;
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(SinglePlan, _first, _second);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetFailure(task, 1)).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(observer.GetLane(task, SecondLane)!.Host).IsEqualTo(North);
        await Assert.That(observer.GetText(task)).Contains("usage limit reached, next try at");
        await Assert.That(grid.Masters[1].Catalog[0].IsAvailable(TimeProvider.System.GetUtcNow())).IsFalse();
    }

    /// <summary>A node that cannot be reached for too long loses its sub-task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LostHostLosesTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[1].Driver.IsStuck = true;
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(SinglePlan, _first, _second);
        await Wait.UntilAsync(() => observer.GetPhase(task, 1) == RunPhase.Running);
        grid.Nodes[1].Relay.Cut();
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetFailure(task, 1)).IsEqualTo(RunFailure.Unreachable);
        await Assert.That(observer.GetText(task, SecondLane)).IsEqualTo("alpha");
    }

    /// <summary>A host that gets another address in the middle of a sub-task keeps the sub-task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewAddressKeepsTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var (master, observer) = (grid.Masters[0], grid.Masters[0].Observer);
        var task = grid.Start(QuestionPlan, _first, _second);
        await Wait.UntilAsync(() => observer.Approval > 0);

        // The next task looks at the list of hosts again.
        grid.Introduce("192.0.2.1", "127.0.0.1");
        var other = grid.Start(SinglePlan, _first, _second);
        await master.ReachAsync(other, RunPhase.Completed);
        await Assert.That(observer.GetLane(other, 1)!.Host).IsEqualTo(South);

        master.Link.ResolveApproval(task, observer.Approval, allowed: true);
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(observer.GetText(task, 1)).IsEqualTo("allowed");
        await Assert.That(observer.GetLane(task, SecondLane)).IsNull();
    }

    /// <summary>The next orchestrator takes over when the first one is lost, and the first one steps back when it returns.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NextOrchestratorTakesOver()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[0].Driver.IsStuck = true;

        var task = grid.Start(Plan, _both, _both);
        await grid.Masters[0].ReachAsync(task, RunPhase.Running);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);
        grid.Nodes[0].Relay.Cut();
        grid.Nodes[1].Relay.Cut();
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == task && run.Epoch == 1));
        _ = grid.Masters[1].Link.AttachRun(task, 0);
        await grid.Masters[1].ReachAsync(task, RunPhase.Completed);
        await Assert.That(grid.Masters[1].Observer.GetText(task)).Contains(LastResult);

        grid.Nodes[1].Relay.Restore();
        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
        await Assert.That(grid.Masters[0].Observer.GetMessage(task)).Contains("took over");
    }

    /// <summary>An orchestrator that is out of usage hands the task to the next one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LimitedOrchestratorHandsOver()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[0].Driver.Failure = RunFailure.UsageLimit;

        var task = grid.Start(Plan, _both, _both);
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == task));
        _ = grid.Masters[1].Link.AttachRun(task, 0);

        await grid.Masters[1].ReachAsync(task, RunPhase.Completed);
        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
    }

    /// <summary>A task continues after its host was restarted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TaskSurvivesRestart()
    {
        await using var grid = await TestGrid.StartAsync(North);
        grid.Nodes[0].Driver.IsStuck = true;
        var task = grid.Start(Plan, _first, []);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);

        grid.Nodes[0].Driver.IsStuck = false;
        await grid.Nodes[0].RestartAsync();
        await using var master = new TestMaster(grid.Nodes[0].Endpoint);
        await Wait.UntilAsync(() => master.Observer.Listed.Length > 0);
        _ = master.Link.AttachRun(task, 0);

        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(task)).Contains(LastResult);
    }

    /// <summary>Cancelling a task stops its nodes on every host.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancelStopsEveryNode()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var task = grid.Start(EndlessPlan, _first, _second);
        await Wait.UntilAsync(() => grid.Masters[1].Status.Running == 1);

        grid.Masters[0].Link.CancelRun(task);

        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
        await Wait.UntilAsync(() => grid.Masters[1].Status.Running == 0);
        await Assert.That(grid.Nodes[0].Store.LoadTasks()[0].End.Phase).IsEqualTo(RunPhase.Cancelled);
    }
}
