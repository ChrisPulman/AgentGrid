// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises provider status through the authenticated Master and command-line routes.</summary>
internal sealed class MemoryProviderStatusTests
{
    /// <summary>Both clients report the same scope, last operation and local and cloud provider modes.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task Status_PairedTask_ReportsSameProviderModesToMasterAndCommandLine()
    {
        await using var grid = new TestGrid();
        grid.Nodes.Add(new("Local owner"));
        grid.Nodes.Add(new(new FakeSampler(), "Cloud worker", AgentKind.Codex, true));
        foreach (var node in grid.Nodes)
        {
            var master = new TestMaster(node.Endpoint);
            grid.Masters.Add(master);
            await master.ReadyAsync(node.Driver.Kind, Wait.Patience);
        }

        grid.Introduce("127.0.0.1");
        const string operation = "status";
        const string plan = """{"tasks":[{"id":"inspect","node":"n1","prompt":"Inspect the observatory panels."}]}""";
        var request = grid.Create(FakeDriver.PlanMark + plan, [0], [1]) with { SharedMemory = true, AllowCloudMemory = true };
        var owner = grid.Masters[0];
        _ = owner.Link.StartTask(request);
        await owner.ReachAsync(request.TaskId, RunPhase.Completed);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        _ = await HostCalls.MemoryAsync(owner.Link, request.TaskId, "remember", "The observatory panels use ceramic insulation.", deadline.Token);
        var status = await HostCalls.MemoryAsync(owner.Link, request.TaskId, operation, string.Empty, deadline.Token);
        await using var output = new StringWriter();
        await Assert.That(await MemoryCommand.RunAsync(grid.Nodes[0].Endpoint, request.TaskId, operation, string.Empty, output, deadline.Token)).IsEqualTo(0);
        using var reply = JsonDocument.Parse(output.ToString());
        var cliStatus = reply.RootElement.GetProperty("text").GetString();
        var saved = grid.Nodes[0].Store.LoadTasks().Find(item => item.Request.TaskId == request.TaskId)!;

        await Assert.That(saved.Binding.Id).IsNotEqualTo(Guid.Empty);
        await Assert.That(grid.Nodes[1].Driver.Requests.ToArray().Length).IsGreaterThan(0);
        await Assert.That(status).Contains($"conversation {saved.Binding.Id:N}").And.Contains("generation 0").And.Contains("cloud export allowed");
        await Assert.That(status).Contains("Last successful operation: remember at");
        await Assert.That(status).Contains("Orchestrator · Claude · MCP + mediation").And.Contains("Worker 1 · Codex · cloud mediation");
        await Assert.That(saved.MemoryModes.Find(saved.Leader)?.Kind).IsEqualTo(AgentKind.Claude);
        await Assert.That(saved.MemoryModes.Find(saved.Request.Workers[0])?.Hosted).IsTrue();
        await Assert.That(status).Contains("Cloud worker (").And.Contains("read and write · last used");
        await Assert.That(cliStatus).IsEqualTo(status);
        await grid.Nodes[0].RestartAsync();
        await using var restored = new TestMaster(grid.Nodes[0].Endpoint);
        await restored.ReadyAsync();
        var recovered = await HostCalls.MemoryAsync(restored.Link, request.TaskId, operation, string.Empty, deadline.Token);
        await Assert.That(recovered).Contains("Worker 1 · Codex · cloud mediation · Cloud worker (").And.Contains("read and write · last used");
    }
}
