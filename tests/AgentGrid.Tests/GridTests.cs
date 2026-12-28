// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests plans and the trust between hosts.</summary>
internal sealed class GridTests
{
    /// <summary>The port of the pretend hosts.</summary>
    private const int Port = 1;

    /// <summary>The seed of the pretend master.</summary>
    private const string Seed = "seed";

    /// <summary>The first host.</summary>
    private static readonly GridHost _north = new(Guid.NewGuid(), "North", ["n"], Port, "f1");

    /// <summary>The second host.</summary>
    private static readonly GridHost _south = new(Guid.NewGuid(), "South", ["s"], Port, "f2");

    /// <summary>Switching memory consent starts a screened session with public history and steering.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QueuedTransferScreensHistory()
    {
        var state = CreateState();
        state.Request = state.Request with { History = "earlier decision" };
        state.Session = "old account session";
        state.RememberSteering(["keep the tests", "password=private-value"]);
        state.Result = "token=private-answer";
        state.IsFinished = true;
        state.End = new(RunPhase.Completed);
        state.SetQueue([new(state.Request.TaskId, "next") { SharedMemory = true }]);
        var next = state.CreateNext()!;
        await Assert.That(next.Request.SessionId).IsEmpty();
        await Assert.That(next.Request.History).Contains("earlier decision").And.Contains("keep the tests").And.Contains("Sensitive message omitted");
        await Assert.That(next.Request.History).DoesNotContain("private-value").And.DoesNotContain("private-answer").And.DoesNotContain("old account session");
    }

    /// <summary>A plan is found at the end of an answer, even when its prompts contain code.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PlanIsRead()
    {
        var state = CreateState();
        const string Answer = """
            I will split this.
            ```agentgrid
            {"tasks":[{"id":"api","node":"n1","prompt":"Write\n```cs\ncode\n```"},{"prompt":"Check it","node":"me","after":["api"]}]}
            ```
            """;

        var problem = PlanParser.Read(Answer, state, out var tasks, out _, out _);

        await Assert.That(problem).IsEmpty();
        await Assert.That(tasks!.Count).IsEqualTo(state.Request.Workers.Length + 1);
        await Assert.That(tasks[0].Preferred).IsEqualTo(state.Request.Workers[0]);
        await Assert.That(tasks[1].Preferred).IsEqualTo(state.Leader);
        await Assert.That(tasks[1].After[0]).IsEqualTo("api");
    }

    /// <summary>A plan that cannot be used is explained, and an answer without one is final.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="hasProblem">Whether the orchestrator must correct it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("All done.", false)]
    [Arguments("```agentgrid\nnot json\n```", true)]
    [Arguments("```agentgrid\n{\"tasks\":[]}\n```", true)]
    [Arguments("```agentgrid\n{\"tasks\":[{\"id\":\"a\"}]}\n```", true)]
    internal async Task UnusablePlanIsExplained(string answer, bool hasProblem)
    {
        var problem = PlanParser.Read(answer, CreateState(), out var tasks, out _, out _);

        await Assert.That(problem.Length > 0).IsEqualTo(hasProblem);
        await Assert.That(tasks).IsNull();
    }

    /// <summary>Each host can check the secret of the other one, and no secret works in both directions.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostsGetMatchingSecrets()
    {
        GridHost[] hosts = [_north, _south];
        var north = GridPlanner.CreateFor(_north.HostId, hosts, Seed)[0];
        var south = GridPlanner.CreateFor(_south.HostId, hosts, Seed)[0];

        await Assert.That(north.HostId).IsEqualTo(_south.HostId);
        await Assert.That(Secrets.Hash(north.Token)).IsEqualTo(south.TrustHash);
        await Assert.That(Secrets.Hash(south.Token)).IsEqualTo(north.TrustHash);
        await Assert.That(north.Token).IsNotEqualTo(south.Token);
    }

    /// <summary>Memory handoff rejects ambiguous credentials and a connection selected from another grid.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MemoryPeerMustHaveAnUnambiguousGridOwner()
    {
        using var folder = new TestFolder();
        var directory = new GridDirectory(new(folder.Path));
        const string owner = "grid owner";
        const string anotherOwner = "another grid owner";
        GridHost[] hosts = [_north, _south];
        var member = GridPlanner.CreateFor(_north.HostId, hosts, Seed)[0];
        var other = GridPlanner.CreateFor(_north.HostId, hosts, "other seed")[0];
        directory.Set(owner, [member]);
        directory.Set(anotherOwner, [other]);

        await Assert.That(directory.FindMemoryPeer(member.TrustHash)).IsEqualTo((owner, _south.HostId));
        await Assert.That(directory.OwnsConnection(owner, member)).IsTrue();
        await Assert.That(directory.OwnsConnection(owner, other)).IsFalse();
        directory.Set(anotherOwner, [member]);
        await Assert.That(directory.FindMemoryPeer(member.TrustHash)).IsEqualTo((string.Empty, Guid.Empty));
    }

    /// <summary>A host that a master introduced may hand out work but may not change this host.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IntroducedHostCannotChangeSettings()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var self = new GridHost(node.Settings.Id, node.Settings.Name, node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        _ = master.Link.SetGrid(GridPlanner.CreateFor(self.HostId, [self, _south], Seed));
        var token = GridPlanner.CreateFor(_south.HostId, [self, _south], Seed)[0].Token;

        await using var peer = new TestMaster(node.Endpoint with { Token = token });
        await peer.ReadyAsync();
        peer.Link.SetLimits(new(1, 1, 0, 1, PermissionLevel.ReadOnly));
        var run = peer.Start("hello");
        await peer.ReachAsync(run, RunPhase.Completed);

        await Assert.That(peer.Limits!.MaxPermission).IsEqualTo(node.Settings.Limits.MaxPermission);
    }

    /// <summary>A master that was removed is disconnected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RevokedMasterIsDisconnected()
    {
        await using var node = new TestNode();
        var token = Secrets.CreateToken();
        node.Store.SaveMasters([new("Old", Secrets.Hash(token), DateTimeOffset.UnixEpoch)]);
        await using var master = new TestMaster(node.Endpoint with { Token = token });
        await master.ReadyAsync();

        node.Store.SaveMasters([]);

        await Wait.UntilAsync(() => master.State.State == LinkState.Refused);
    }

    /// <summary>Creates a task with one orchestrator and one worker.</summary>
    /// <returns>The task.</returns>
    private static TaskState CreateState() => new() { Request = new(Guid.NewGuid(), "go", [CreateNode(_north)], [CreateNode(_south)], string.Empty, string.Empty) };

    /// <summary>Creates a node.</summary>
    /// <param name="host">Its host.</param>
    /// <returns>The node.</returns>
    private static NodeProfile CreateNode(GridHost host) =>
        new(host.HostId, "agent", host.Name, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
}
