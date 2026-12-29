// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises provider identities through real authenticated hosts and scripted provider responses.</summary>
internal sealed class ProviderMemoryMatrixTests
{
    /// <summary>The common query.</summary>
    private const string Panels = "observatory panels";

    /// <summary>Search operation.</summary>
    private const string Recall = "recall";

    /// <summary>The reviewed fact contributed by the writer.</summary>
    private const string Fact = "The observatory panels use cobalt ceramic insulation.";

    /// <summary>The fact a read-only worker must never persist.</summary>
    private const string DeniedFact = "The observatory panels use forbidden amber insulation.";

    /// <summary>All provider identities share owner-scoped recall, remote write-back and read-only denial.</summary>
    /// <param name="kind">The provider identity advertised by both remote workers.</param>
    /// <param name="isCloud">Whether the workers use the cloud execution route.</param>
    /// <returns>The distributed test.</returns>
    [Test]
    [Arguments(AgentKind.Claude, false)]
    [Arguments(AgentKind.Codex, false)]
    [Arguments(AgentKind.Copilot, false)]
    [Arguments(AgentKind.Grok, false)]
    [Arguments(AgentKind.OpenCode, false)]
    [Arguments(AgentKind.Antigravity, false)]
    [Arguments(AgentKind.Muse, false)]
    [Arguments(AgentKind.Pi, false)]
    [Arguments(AgentKind.Fx, false)]
    [Arguments(AgentKind.Kiro, false)]
    [Arguments(AgentKind.Other, false)]
    [Arguments(AgentKind.Codex, true)]
    [Arguments(AgentKind.Copilot, true)]
    internal async Task RemoteWorkersShareOnlyAuthorizedConversationMemory(AgentKind kind, bool isCloud)
    {
        await using var grid = new TestGrid();
        grid.Nodes.Add(new("Master host"));
        grid.Nodes.Add(new("Leader host"));
        grid.Nodes.Add(new(new FakeSampler(), "Writer host", kind, isCloud));
        grid.Nodes.Add(new(new FakeSampler(), "Reader host", kind, isCloud));
        await ConnectAsync(grid);
        const int leaderIndex = 1;
        const int writerIndex = 2;
        const int readerIndex = 3;
        const string plan = """{"tasks":[{"id":"write","node":"n1","prompt":"Record panels."},{"id":"read","node":"n2","after":["write"],"prompt":"Recall the observatory panels."}]}""";
        grid.Nodes[writerIndex].Driver.Respond = static request => Reply(request, Fact);
        grid.Nodes[readerIndex].Driver.Respond = static request => Reply(request, DeniedFact);
        var writable = grid.Profile(writerIndex);
        var readOnly = grid.Profile(readerIndex) with { Permission = PermissionLevel.ReadOnly };
        var request = grid.Create(FakeDriver.PlanMark + plan, [leaderIndex], [writerIndex, readerIndex]) with
        {
            SharedMemory = true,
            AllowCloudMemory = true,
            Workers = [writable, readOnly],
        };
        var leader = grid.Masters[leaderIndex];
        _ = leader.Link.StartTask(request);
        await leader.ReachAsync(request.TaskId, RunPhase.Completed);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var recalled = await HostCalls.MemoryAsync(leader.Link, request.TaskId, Recall, Panels, deadline.Token);
        await Assert.That(recalled).Contains(Fact);
        await Assert.That(recalled).DoesNotContain(DeniedFact);
        await Assert.That(await HostCalls.MemoryAsync(leader.Link, request.TaskId, "status", string.Empty, deadline.Token)).Contains("Stored records: 1");
        var reads = grid.Nodes[readerIndex].Driver.Requests.ToArray();
        var binding = reads[0].MemoryBinding;
        await Assert.That(binding.Owner).IsEqualTo(grid.Nodes[leaderIndex].Settings.Id);
        await Assert.That(binding.Id).IsNotEqualTo(Guid.Empty);
        await Assert.That(grid.Nodes[writerIndex].Driver.Requests.ToArray()[0].MemoryBinding).IsEqualTo(binding);
        await Assert.That(Array.Exists(reads, static run => run.Instructions.Contains(Fact, StringComparison.Ordinal))).IsTrue();
        await Assert.That(Array.Exists(reads, static run => run.Instructions.Contains("Memory is read-only", StringComparison.Ordinal))).IsTrue();
        await Assert.That(Array.Exists(reads, run => isCloud == string.IsNullOrEmpty(run.MemoryEndpoint))).IsTrue();
        const int turns = 2;
        await Assert.That(grid.Nodes[writerIndex].Driver.Requests.Count).IsEqualTo(turns);
        await Assert.That(() => HostCalls.MemoryAsync(grid.Masters[0].Link, request.TaskId, "status", string.Empty, deadline.Token)).Throws<InvalidOperationException>();
        await CheckRecoveryAsync(grid, request, binding);
    }

    /// <summary>Checks Master write-back, fenced promotion, worker cancellation and restart for each route.</summary>
    /// <param name="grid">The paired grid.</param>
    /// <param name="previous">A completed conversation turn.</param>
    /// <param name="binding">The original binding.</param>
    /// <returns>The test continuation.</returns>
    private static async Task CheckRecoveryAsync(TestGrid grid, TaskRequest previous, MemoryBinding binding)
    {
        const int worker = 2;
        const string additional = "The observatory panels have reinforced graphite supports.";
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var original = grid.Masters[1];
        _ = await HostCalls.MemoryAsync(original.Link, previous.TaskId, "remember", additional, deadline.Token);
        var next = previous with
        {
            TaskId = Guid.NewGuid(),
            PreviousId = previous.TaskId,
            Orchestrators = [grid.Profile(1), grid.Profile(0)],
            Prompt = FakeDriver.PlanMark + """{"tasks":[{"id":"inspect","node":"n1","prompt":"Recall the observatory panels."}]}""",
        };
        grid.Nodes[1].Driver.Failure = RunFailure.UsageLimit;
        var writer = grid.Nodes[worker].Driver;
        writer.IsStuck = true;
        _ = original.Link.StartTask(next);
        var successor = grid.Masters[0];
        await Wait.UntilAsync(() => Array.Exists(writer.Requests.ToArray(), run => run.TaskId == next.TaskId));
        var turn = Array.Find(writer.Requests.ToArray(), run => run.TaskId == next.TaskId)!;
        await Assert.That(turn.Instructions).Contains(additional);
        await Assert.That(turn.MemoryBinding).IsEqualTo(binding with { Owner = grid.Nodes[0].Settings.Id, Generation = 1 });
        await Assert.That(() => HostCalls.MemoryAsync(original.Link, previous.TaskId, "remember", DeniedFact, deadline.Token)).Throws<InvalidOperationException>();
        _ = successor.Link.AttachRun(next.TaskId, 0);
        successor.Link.CancelRun(next.TaskId);
        await successor.ReachAsync(next.TaskId, RunPhase.Cancelled);
        await Wait.UntilAsync(() => Array.IndexOf(writer.CancelledTurns.ToArray(), next.TaskId) >= 0);
        writer.IsStuck = false;
        await grid.Nodes[0].RestartAsync();
        await using var reconnected = new TestMaster(grid.Nodes[0].Endpoint);
        await reconnected.ReadyAsync();
        var facts = await HostCalls.MemoryAsync(reconnected.Link, next.TaskId, Recall, Panels, deadline.Token);
        await Assert.That(facts).Contains(Fact).And.Contains(additional);
        await Assert.That(facts).DoesNotContain(DeniedFact);
        var resumed = next with { TaskId = Guid.NewGuid(), PreviousId = next.TaskId, Orchestrators = [next.Orchestrators[1]] };
        writer.Respond = static _ => "Inspection complete.";
        _ = reconnected.Link.StartTask(resumed);
        await reconnected.ReachAsync(resumed.TaskId, RunPhase.Completed);
        var afterRestart = Array.Find(writer.Requests.ToArray(), run => run.TaskId == resumed.TaskId);
        await Assert.That(afterRestart).IsNotNull();
        await Assert.That(afterRestart!.MemoryBinding).IsEqualTo(turn.MemoryBinding);
        await Assert.That(afterRestart.Instructions).Contains(Fact).And.Contains(additional);
        await Assert.That(afterRestart.Instructions).DoesNotContain(DeniedFact);
    }

    /// <summary>Pairs the hosts after each selected provider has been discovered.</summary>
    /// <param name="grid">The configured grid.</param>
    /// <returns>The pairing task.</returns>
    private static async Task ConnectAsync(TestGrid grid)
    {
        foreach (var node in grid.Nodes)
        {
            var master = new TestMaster(node.Endpoint);
            grid.Masters.Add(master);
            await master.ReadyAsync(node.Driver.Kind, Wait.Patience);
        }

        grid.Introduce("127.0.0.1");
    }

    /// <summary>Creates one nonce-bound contribution and then completes the original task.</summary>
    /// <param name="request">The current provider turn.</param>
    /// <param name="fact">The attempted factual contribution.</param>
    /// <returns>A structured contribution or a final answer.</returns>
    private static string Reply(RunRequest request, string fact)
    {
        if (request.Prompt.Contains("Memory request completed", StringComparison.Ordinal))
        {
            return "Recorded.";
        }

        var nonce = request.Instructions.Split("\"agentGridMemory\":\"")[1].Split('"')[0];
        return $$"""{"agentGridMemory":"{{nonce}}","operation":"remember","text":"{{fact}}"}""";
    }
}
