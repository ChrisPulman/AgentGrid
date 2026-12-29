// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks platform guidance without changing the selected worker roster.</summary>
internal sealed class ExecutionEnvironmentPromptTests
{
    /// <summary>Both leader and actual worker receive their authenticated host OS.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SelectedAgentsKnowTheirExecutionPlatform()
    {
        await using var grid = await TestGrid.StartAsync("North", "South");
        var task = grid.Start(FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""", [0], [1]);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);
        var leader = grid.Nodes[0].Driver.Requests.ToArray()[0];
        var worker = grid.Nodes[1].Driver.Requests.ToArray()[0];
        await Assert.That(leader.Instructions).Contains($"Your execution environment: {ExecutionPlatform.Current}");
        await Assert.That(leader.Instructions).Contains("Only the listed ready nodes");
        await Assert.That(leader.Prompt).Contains($"Execution environment: {ExecutionPlatform.Current}");
        await Assert.That(worker.Instructions).Contains($"Your execution environment: {ExecutionPlatform.Current}");
        await Assert.That(worker.Prompt).IsEqualTo("alpha");
        await Assert.That(leader.Prompt).DoesNotContain("Hosted jobs only see");
    }

    /// <summary>The selected cloud runner survives task transport to the leader.</summary>
    /// <returns>The roster verification.</returns>
    [Test]
    internal async Task ShowsConfiguredCloudRunner()
    {
        await using var grid = new TestGrid();
        grid.Nodes.Add(new("Lead"));
        grid.Nodes.Add(new(new FakeSampler(), "Cloud", AgentKind.Copilot, true));
        foreach (var node in grid.Nodes)
        {
            var master = new TestMaster(node.Endpoint);
            grid.Masters.Add(master);
            await master.ReadyAsync(node.Driver.Kind, Wait.Patience);
        }

        grid.Introduce("127.0.0.1");
        var request = grid.Create("List environments", [0], [1]);
        request.Workers[0] = request.Workers[0] with { CloudPlatform = ExecutionPlatform.Windows };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        var leader = grid.Nodes[0].Driver.Requests.ToArray()[0];
        await Assert.That(leader.Prompt).Contains("Execution environment: Windows (expected hosted job OS");
        await Assert.That(leader.Prompt).Contains("GitHub project files only").And.Contains("matching a pushed branch tip");
        await Assert.That(leader.Prompt).Contains("unpushed commits").And.Contains("ready selected agent on a connected computer");
        await Assert.That(leader.Prompt).Contains("Never publish").And.Contains("another node has taken over");
    }

    /// <summary>A disconnected remote host must not inherit the local OS, and worker labels remain stable.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownRemotePlatformPreservesSelectedRoster()
    {
        using var folder = new TestFolder();
        var self = new NodeIdentity(Guid.NewGuid(), "Host", "win-x64", string.Empty, []);
        await using var hosts = new PeerHosts(self, static () => new(["127.0.0.1"], 1, "none", "none"), new(new NodeStore(folder.Path)), static (_, _, _) => { }, TimeProvider.System);
        var leader = new NodeProfile(self.Id, "leader", "Leader", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var worker = leader with { HostId = Guid.NewGuid(), InstallationId = "worker", Name = "Worker" };
        var state = new TaskState { Request = new(Guid.NewGuid(), "task", [leader], [worker], string.Empty, string.Empty) };
        var writer = new PromptWriter(state, hosts);
        await Assert.That(hosts.PlatformFor(leader)).IsEqualTo("win-x64");
        await Assert.That(hosts.PlatformFor(worker)).IsEqualTo(string.Empty);
        await Assert.That(writer.WriteTurn()).Contains("- n1: Worker").And.Contains("Execution environment: Unknown").And.Contains("- me: Leader");
        await Assert.That(writer.LabelFor(worker)).IsEqualTo("n1");
    }
}
