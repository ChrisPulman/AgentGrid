// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises production hosted drivers behind an authenticated worker with local job commands.</summary>
internal sealed class CloudMemoryTransportTests
{
    /// <summary>Fact available only through the leader's memory.</summary>
    private const string Original = "The observatory panels use cobalt ceramic insulation.";

    /// <summary>Updated fact to be retrieved independently by the Master.</summary>
    private const string Update = "The greenhouse panels use amber glass insulation.";

    /// <summary>Each driver must receive scoped recall, submit an authenticated contribution and finish its follow-up.</summary>
    /// <param name="kind">Cloud worker identity.</param>
    /// <returns>The distributed conversation.</returns>
    [Test]
    [Arguments(AgentKind.Codex)]
    [Arguments(AgentKind.Copilot)]
    internal async Task MasterReadsHostedContribution(AgentKind kind)
    {
        using var cloud = await CloudRepository.CreateAsync();
        await using var grid = new TestGrid();
        grid.Nodes.Add(new("Memory owner"));
        grid.Nodes.Add(new(new FakeSampler(), "Hosted worker", kind, true));
        var jobs = new Jobs(cloud);
        var worker = grid.Nodes[1].Driver;
        worker.TurnDriver = jobs.Create(kind);
        foreach (var node in grid.Nodes)
        {
            var connection = new TestMaster(node.Endpoint);
            grid.Masters.Add(connection);
            await connection.ReadyAsync(node.Driver.Kind, Wait.Patience);
        }

        grid.Introduce("127.0.0.1");
        var master = grid.Masters[0];
        var seed = grid.Create("Prepare panels.", [0], []) with { SharedMemory = true, AllowCloudMemory = true };
        _ = master.Link.StartTask(seed);
        await master.ReachAsync(seed.TaskId, RunPhase.Completed);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        _ = await HostCalls.MemoryAsync(master.Link, seed.TaskId, "remember", Original, timeout.Token);
        var remote = grid.Profile(1) with { Permission = PermissionLevel.AutoEdit, WorkingDirectory = cloud.Project.Root };
        const string plan = """{"tasks":[{"id":"review","node":"n1","prompt":"Recall the observatory panels."}]}""";
        var request = seed with { TaskId = Guid.NewGuid(), PreviousId = seed.TaskId, Prompt = FakeDriver.PlanMark + plan, Workers = [remote] };
        _ = master.Link.StartTask(request);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        const int turns = 2;
        await Assert.That(jobs.Inputs.Count).IsEqualTo(turns).Because(master.Observer.GetText(request.TaskId));
        await Assert.That(jobs.Inputs[0]).Contains(Original);
        await Assert.That(jobs.Inputs[1]).Contains("Memory request completed");
        foreach (var payload in jobs.Inputs)
        {
            await Assert.That(payload).DoesNotContain(grid.Nodes[0].Endpoint.Token);
            await Assert.That(payload).DoesNotContain(grid.Nodes[1].Endpoint.Token);
        }

        foreach (var turn in worker.Requests)
        {
            await Assert.That(turn.MemoryEndpoint).IsEqualTo(string.Empty);
            await Assert.That(turn.MemoryBinding.Owner).IsEqualTo(grid.Nodes[0].Settings.Id);
        }

        var result = await HostCalls.MemoryAsync(master.Link, request.TaskId, "recall", "greenhouse panels", timeout.Token);
        await Assert.That(result).Contains(Update);
    }

    /// <summary>Replaces only external CLI commands and records what actually crossed that boundary.</summary>
    /// <param name="cloud">Disposable Git origin.</param>
    private sealed class Jobs(CloudRepository cloud)
    {
        /// <summary>The branch created by the simulated hosted job.</summary>
        private const string Branch = "copilot/memory";

        /// <summary>Current simulated GitHub session.</summary>
        private string _id = string.Empty;

        /// <summary>Gets the serialized task inputs.</summary>
        internal List<string> Inputs { get; } = [];

        /// <summary>Builds the production driver with a fixture transport.</summary>
        /// <param name="kind">Hosted provider.</param>
        /// <returns>Driver with no external network dependency.</returns>
        internal IAgentDriver Create(AgentKind kind)
        {
            if (kind == AgentKind.Copilot)
            {
                return new CopilotCloudDriver((_, _, arguments, text, _) => GitHubAsync(arguments, text), TimeSpan.Zero);
            }

            var agent = new CloudAgent(text =>
            {
                Inputs.Add(text);
                string[] lines =
                [
                    """{"type":"thread.started","thread_id":"thread-1"}""",
                    $$"""{"type":"item.completed","item":{"type":"agent_message","text":{{Reply()}} } }""",
                    """{"type":"turn.completed"}""",
                ];
                return Task.FromResult(lines);
            });
            return new CodexCloudDriver((_, _, arguments) => agent.Start(arguments));
        }

        /// <summary>Returns one job-specific PR body for each request.</summary>
        /// <param name="arguments">GitHub command.</param>
        /// <param name="text">Standard input.</param>
        /// <returns>Simulated command output.</returns>
        private async Task<GitResult> GitHubAsync(string[] arguments, string text)
        {
            if (arguments[1] == "create")
            {
                Inputs.Add(text);
                _id = Guid.NewGuid().ToString();
                await cloud.PushAsync(Branch, _id);
                return new(0, $"https://github.com/{CloudRepository.Name}/pull/{Inputs.Count}/agent-sessions/{_id}\n", string.Empty);
            }

            var result = arguments[0] == "pr"
                ? $$"""{"body":{{Reply()}},"headRefName":"{{Branch}}"}"""
                : $$"""{"id":"{{_id}}","state":"completed","pullRequestUrl":"https://github.com/{{CloudRepository.Name}}/pull/{{Inputs.Count}}"}""";
            return new(0, result, string.Empty);
        }

        /// <summary>Responds only to the challenge actually received by this job.</summary>
        /// <returns>JSON string for the protocol transport.</returns>
        private string Reply()
        {
            const string marker = "\"agentGridMemory\":\"";
            if (Inputs.Count != 1 || !Inputs[0].Contains(marker, StringComparison.Ordinal))
            {
                return "\"Complete\"";
            }

            var challenge = Inputs[0].Split(marker)[1].Split('"')[0];
            return JsonSerializer.Serialize($$"""{"agentGridMemory":"{{challenge}}","operation":"remember","text":"{{Update}}"}""");
        }
    }
}
