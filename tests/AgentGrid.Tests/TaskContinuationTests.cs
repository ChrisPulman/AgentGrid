// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies durable turn ordering over real pinned connections.</summary>
internal sealed class TaskContinuationTests
{
    /// <summary>Parent and single child.</summary>
    private const int TurnCount = 2;

    /// <summary>Stable order option.</summary>
    private const string Order = "--order";

    /// <summary>Parent option.</summary>
    private const string Parent = "--id";

    /// <summary>Idle conversation command.</summary>
    private const string Follow = "follow-up";

    /// <summary>Verifies model selection, session continuity and repeat delivery.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RetryAfterCompletion()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = Guid.NewGuid();
        var options = TaskOptions.Parse(["submit", Parent, id.ToString(), "--installation", master.Catalog[0].Id, "--directory", node.Folder,
            "--model", FakeDriver.Model, "--thread", "true"]);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, "first", TextWriter.Null, timeout.Token);
        _ = master.Link.AttachRun(id, 0);
        await master.ReachAsync(id, RunPhase.Completed);
        string[] args = [Follow, Parent, id.ToString(), Order, Guid.NewGuid().ToString()];
        const string next = "second";
        var disconnected = new StringWriter();
        await disconnected.DisposeAsync();
        using var input = new StringReader(next);
        await Assert.That(async () => await TaskContinuation.RunAsync(node.Endpoint, args, input, disconnected, timeout.Token)).Throws<ObjectDisposedException>();
        var child = await DeliverAsync(node, args, next, timeout.Token);
        await Assert.That(child).IsNotEqualTo(id);
        _ = master.Link.AttachRun(child, 0);
        await master.ReachAsync(child, RunPhase.Completed);
        await Assert.That(await DeliverAsync(node, args, next, timeout.Token)).IsEqualTo(child);
        await Assert.That(async () => await DeliverAsync(node, args, "changed", timeout.Token)).Throws<InvalidOperationException>();
        var turns = node.Driver.Requests.ToArray();
        await Assert.That(turns.Length).IsEqualTo(TurnCount);
        await Assert.That(turns[0].Model).IsEqualTo(FakeDriver.Model);
        await Assert.That(turns[1].SessionId).IsNotEmpty();
    }

    /// <summary>A queued order waits for a desktop response and survives a disconnected caller.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task QueueAtApproval()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = Guid.NewGuid();
        var options = new TaskOptions(TaskOptions.Submit, id, master.Catalog[0].Id, node.Folder, PermissionLevel.Supervised) { Thread = true };
        using var timeout = new CancellationTokenSource(Wait.Patience);
        node.Driver.Answers.Enqueue("""
            ```agentgrid
            {"questions":[{"title":"Colour","question":"Which colour?","options":[{"label":"Blue"},{"label":"Red"}]}]}
            ```
            """);
        node.Driver.Answers.Enqueue("Blue selected.");
        node.Driver.Answers.Enqueue("Child completed.");
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, "Choose a colour", TextWriter.Null, timeout.Token);
        _ = master.Link.AttachRun(id, 0);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        var order = Guid.NewGuid();
        string[] args = [Follow, Parent, id.ToString(), Order, order.ToString()];
        const string next = "next";
        await Assert.That(async () => await DeliverAsync(node, args, next, timeout.Token)).Throws<InvalidOperationException>();
        args[0] = "queue";
        await Assert.That(await DeliverAsync(node, args, next, timeout.Token)).IsEqualTo(id);
        await Assert.That(await DeliverAsync(node, args, next, timeout.Token)).IsEqualTo(id);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
        master.Link.ResolveApproval(id, master.Observer.Approval, new(IsAllowed: true, ["Blue"]));
        await Wait.UntilAsync(() => Array.Exists(master.Observer.Listed, item => item.OrderId == order && item.Phase == RunPhase.Completed));
        await using var listing = new StringWriter();
        _ = await TaskThread.RunAsync(node.Endpoint, ["list"], listing, timeout.Token);
        using var snapshot = JsonDocument.Parse(listing.ToString());
        var found = false;
        foreach (var entry in snapshot.RootElement.GetProperty("threads").EnumerateArray())
        {
            found |= entry.GetProperty("orderId").GetGuid() == order && entry.GetProperty("previousId").GetGuid() == id;
        }

        await Assert.That(found).IsTrue();
        const int expectedRequests = 3;
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(expectedRequests);
    }

    /// <summary>Uses fresh streams and a new connection for each delivery.</summary>
    /// <param name="node">Real TLS host.</param>
    /// <param name="args">Command.</param>
    /// <param name="text">Prompt.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>The acknowledged task.</returns>
    private static async Task<Guid> DeliverAsync(TestNode node, string[] args, string text, CancellationToken token)
    {
        using var input = new StringReader(text);
        await using var output = new StringWriter();
        _ = await TaskContinuation.RunAsync(node.Endpoint, args, input, output, token);
        using var reply = JsonDocument.Parse(output.ToString());
        return reply.RootElement.GetProperty("taskId").GetGuid();
    }
}
