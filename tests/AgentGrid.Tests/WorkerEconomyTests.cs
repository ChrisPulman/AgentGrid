// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises per-task model choice through the real leader plan and remote dispatch.</summary>
internal sealed class WorkerEconomyTests
{
    /// <summary>The explicitly configured inexpensive model.</summary>
    private const string Economy = "configured-economy";

    /// <summary>Verifies two tasks on one worker retain their individual model choices.</summary>
    /// <returns>The prompt, dispatch and leader assertions.</returns>
    [Test]
    internal async Task SelectsEconomyOnlyForTheRequestedSubtask()
    {
        await using var grid = await StartAsync();
        const string Prompt = FakeDriver.PlanMark + """
            {"tasks":[{"id":"a","node":"n1","prompt":"normal step"},{"id":"b","node":"n1","prompt":"simple step","after":["a"],"useLowerCostModel":true}]}
            """;
        var request = grid.Create(Prompt, [0], [1]);
        request.Workers[0] = request.Workers[0] with { Model = FakeDriver.Model, Effort = "low", EconomyModel = Economy };
        request.Orchestrators[0] = request.Orchestrators[0] with { Model = FakeDriver.Model, Effort = "low", EconomyModel = Economy };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);

        var workers = grid.Nodes[1].Driver.Requests.ToArray();
        const int ExpectedRuns = 2;
        await Assert.That(workers.Length).IsEqualTo(ExpectedRuns);
        await Assert.That(workers[0].Prompt).Contains("normal step");
        await Assert.That(workers[0].Model).IsEqualTo(FakeDriver.Model);
        await Assert.That(workers[0].Effort).IsEqualTo("low");
        await Assert.That(workers[1].Prompt).Contains("simple step");
        await Assert.That(workers[1].Model).IsEqualTo(Economy);
        await Assert.That(workers[1].Effort).IsEqualTo(string.Empty);
        var leaders = grid.Nodes[0].Driver.Requests.ToArray();
        await Assert.That(leaders.Length > 1).IsTrue();
        await Assert.That(leaders[0].Instructions).Contains("useLowerCostModel");
        await Assert.That(leaders[0].Prompt).Contains(Economy);
        foreach (var leader in leaders)
        {
            await Assert.That(leader.Model).IsEqualTo(FakeDriver.Model);
            await Assert.That(leader.Effort).IsEqualTo("low");
        }
    }

    /// <summary>Never invents a model choice when the explicit configuration cannot be resolved.</summary>
    /// <param name="economy">The configured alternative.</param>
    /// <param name="primary">The configured primary.</param>
    /// <returns>The dispatched model assertions.</returns>
    [Test]
    [Arguments("missing-economy", FakeDriver.Model)]
    [Arguments("", FakeDriver.Model)]
    [Arguments(Economy, "missing-primary")]
    internal async Task KeepsPrimaryWhenEconomyChoiceCannotBeValidated(string economy, string primary)
    {
        await using var grid = await StartAsync();
        const string Prompt = FakeDriver.PlanMark + """
            {"tasks":[{"id":"a","node":"n1","prompt":"simple step","useLowerCostModel":true,"model":"unrelated-model"}]}
            """;
        var request = grid.Create(Prompt, [0], [1]);
        request.Workers[0] = request.Workers[0] with { Model = primary, Effort = "low", EconomyModel = economy };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        var runs = grid.Nodes[1].Driver.Requests.ToArray();
        await Assert.That(runs.Length).IsEqualTo(1);
        await Assert.That(runs[0].Model).IsEqualTo(primary);
        await Assert.That(runs[0].Effort).IsEqualTo("low");
    }

    /// <summary>A catalog default is sufficient to validate an otherwise implicit primary.</summary>
    /// <returns>The child model assertions.</returns>
    [Test]
    internal async Task ResolvesTheDefaultPrimaryBeforeSelectingEconomy()
    {
        await using var grid = await StartAsync();
        const string Prompt = FakeDriver.PlanMark + """
            {"tasks":[{"id":"a","node":"n1","prompt":"simple step","useLowerCostModel":true}]}
            """;
        var request = grid.Create(Prompt, [0], [1]);
        request.Workers[0] = request.Workers[0] with { EconomyModel = Economy };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(grid.Nodes[1].Driver.Requests.ToArray()[0].Model).IsEqualTo(Economy);
    }

    /// <summary>Publishes a known catalog before connecting the masters and introducing the hosts.</summary>
    /// <returns>The connected grid.</returns>
    private static async Task<TestGrid> StartAsync()
    {
        var grid = new TestGrid();
        foreach (var name in new[] { "Leader", "Worker" })
        {
            var node = new TestNode(name);
            grid.Nodes.Add(node);
            node.Driver.Models.AddRange(
            [
                new(Economy, nameof(Economy), string.Empty, IsDefault: false, []),
                new("unrelated-model", "Unrelated", string.Empty, IsDefault: false, []),
            ]);
            await node.RestartAsync();
            var master = new TestMaster(node.Endpoint);
            grid.Masters.Add(master);
            await master.ReadyAsync();
        }

        grid.Introduce("127.0.0.1");
        return grid;
    }
}
