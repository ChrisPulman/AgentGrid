// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks that pausing holds the work on every participating host.</summary>
internal sealed class PauseTests
{
    /// <summary>The second worker and its lane.</summary>
    private const int SecondWorker = 2;

    /// <summary>The original attempt and the continuation.</summary>
    private const int Attempts = 2;

    /// <summary>The session created before pausing.</summary>
    private const string FirstSession = "session-1";

    /// <summary>A plan that starts work on two different hosts.</summary>
    private const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"},{"id":"b","node":"n2","prompt":"beta"}]}""";

    /// <summary>Allows delayed callbacks to expose unwanted advancement.</summary>
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(300);

    /// <summary>A task acknowledges its pause after both workers pause, and can then resume or stop.</summary>
    /// <param name="stop">Whether to stop instead of resuming.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task TaskPauseReachesConcurrentWorkers(bool stop)
    {
        await using var grid = await TestGrid.StartAsync("Leader", "First worker", "Second worker");
        var master = grid.Masters[0];
        var first = grid.Nodes[1].Driver;
        var second = grid.Nodes[SecondWorker].Driver;
        first.IsStuck = true;
        second.IsStuck = true;
        var task = grid.Start(Plan, [0], [1, SecondWorker]);
        await Wait.UntilAsync(() => first.Requests.Count == 1 && second.Requests.Count == 1
            && master.Observer.GetPhase(task, 1) == RunPhase.Running
            && master.Observer.GetPhase(task, SecondWorker) == RunPhase.Running);

        master.Link.SetPaused(task, true);
        await master.ReachAsync(task, RunPhase.Paused);
        await Assert.That(master.Observer.GetPhase(task, 1)).IsEqualTo(RunPhase.Paused);
        await Assert.That(master.Observer.GetPhase(task, SecondWorker)).IsEqualTo(RunPhase.Paused);
        first.IsStuck = false;
        second.IsStuck = false;
        await Task.Delay(_settle);
        await Assert.That(first.Requests.Count).IsEqualTo(1);
        await Assert.That(second.Requests.Count).IsEqualTo(1);
        await Assert.That(grid.Nodes[0].Driver.Requests.Count).IsEqualTo(1);
        await Assert.That(master.Observer.GetPhase(task)).IsEqualTo(RunPhase.Paused);
        await Assert.That(master.Observer.GetText(task, 1)).IsEmpty();
        await Assert.That(master.Observer.GetText(task, SecondWorker)).IsEmpty();

        if (stop)
        {
            master.Link.CancelRun(task);
            await master.ReachAsync(task, RunPhase.Cancelled);
            await Assert.That(first.Requests.Count).IsEqualTo(1);
            await Assert.That(second.Requests.Count).IsEqualTo(1);
            return;
        }

        master.Link.SetPaused(task, false);
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(task, 1)).IsEqualTo("alpha");
        await Assert.That(master.Observer.GetText(task, SecondWorker)).IsEqualTo("beta");
        await RequireSameConversationAsync(first.Requests.ToArray());
        await RequireSameConversationAsync(second.Requests.ToArray());
    }

    /// <summary>A task retains its pause through a host restart and resumes the saved conversation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PausedTaskSurvivesRestart()
    {
        await using var grid = await TestGrid.StartAsync("Leader");
        var node = grid.Nodes[0];
        var master = grid.Masters[0];
        node.Driver.IsStuck = true;
        var run = grid.Start("Continue after the pause", [0], []);
        await master.ReachAsync(run, RunPhase.Running);
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1 && master.Observer.Session == FirstSession);
        master.Link.SetPaused(run, true);
        await master.ReachAsync(run, RunPhase.Paused);
        await node.RestartAsync();
        await using var reconnected = new TestMaster(node.Endpoint);
        await reconnected.ReadyAsync();
        await Assert.That(reconnected.Observer.FirstList ?? []).Contains(item => item.IsTask && item.RunId == run);
        await Assert.That(reconnected.Link.AttachRun(run, 0)).IsTrue();
        await reconnected.ReachAsync(run, RunPhase.Paused);
        node.Driver.IsStuck = false;
        await Task.Delay(_settle);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
        reconnected.Link.SetPaused(run, false);
        await reconnected.ReachAsync(run, RunPhase.Completed);
        var requests = node.Driver.Requests.ToArray();
        await Assert.That(requests.Length).IsEqualTo(Attempts);
        await Assert.That(requests[1].SessionId).IsEqualTo(FirstSession);
    }

    /// <summary>Checks that resuming restarts the same run with its existing session.</summary>
    /// <param name="requests">The requests sent to a worker.</param>
    /// <returns>The checks.</returns>
    private static async Task RequireSameConversationAsync(RunRequest[] requests)
    {
        await Assert.That(requests.Length).IsEqualTo(Attempts);
        await Assert.That(requests[1].RunId).IsEqualTo(requests[0].RunId);
        await Assert.That(requests[1].SessionId).IsEqualTo(FirstSession);
    }
}
