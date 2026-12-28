// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks read-only CLI conversation inspection over the real pinned connection.</summary>
internal sealed class TaskThreadTests
{
    /// <summary>The request deadline in seconds.</summary>
    private const int DeadlineSeconds = 20;

    /// <summary>A public answer.</summary>
    private const string Greeting = "hello from inspection";

    /// <summary>The show operation.</summary>
    private const string Show = "show";

    /// <summary>The identifier option.</summary>
    private const string Identifier = "--id";

    /// <summary>The bounded history property.</summary>
    private const string History = "history";

    /// <summary>Completed history can be inspected without creating another turn.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ListAndShowOverTls()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = master.Start(Greeting, PermissionLevel.ReadOnly);
        await master.ReachAsync(id, RunPhase.Completed);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        await Assert.That(await TaskThread.RunAsync(node.Endpoint, ["list"], output, timeout.Token)).IsEqualTo(0);
        using (var json = JsonDocument.Parse(output.ToString()))
        {
            await Assert.That(json.RootElement.GetProperty("threads")[0].GetProperty("taskId").GetGuid()).IsEqualTo(id);
        }

        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskThread.RunAsync(node.Endpoint, [Show, Identifier, id.ToString()], output, timeout.Token)).IsEqualTo(0);
        using (var json = JsonDocument.Parse(output.ToString()))
        {
            await Assert.That(json.RootElement.GetProperty("answer").GetString()).IsEqualTo(Greeting);
            await Assert.That(json.RootElement.GetProperty(History).GetArrayLength()).IsGreaterThan(0);
            await Assert.That(json.RootElement.GetProperty("truncated").GetBoolean()).IsFalse();
        }

        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>Pending approvals remain pending and unknown identifiers have explicit responses.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task QuestionsAndUnknown()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = master.Start(FakeDriver.AskPrompt);
        await master.ReachAsync(id, RunPhase.AwaitingApproval);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        await Assert.That(await TaskThread.RunAsync(node.Endpoint, [Show, Identifier, id.ToString()], output, timeout.Token)).IsEqualTo(TaskExit.Question);
        using (var json = JsonDocument.Parse(output.ToString()))
        {
            await Assert.That(json.RootElement.GetProperty("pending").GetArrayLength()).IsEqualTo(1);
            await Assert.That(json.RootElement.GetProperty("sequence").GetUInt32()).IsGreaterThan(0U);
        }

        await Assert.That(master.Observer.GetPhase(id)).IsEqualTo(RunPhase.AwaitingApproval);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskThread.RunAsync(node.Endpoint, [Show, Identifier, Guid.NewGuid().ToString()], output, timeout.Token)).IsEqualTo(TaskExit.Unknown);
        using var unknown = JsonDocument.Parse(output.ToString());
        await Assert.That(unknown.RootElement.GetProperty("type").GetString()).IsEqualTo("unknown");
    }

    /// <summary>Output limits retain the latest public events and never include reasoning.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task BoundedReplay()
    {
        const int events = 200;
        const int longText = 4096;
        const int retainedEvents = 128;
        const int answerLimit = 65_536;
        var id = Guid.NewGuid();
        var observer = new TaskThreadObserver(new(id, false, Guid.NewGuid(), 0, RunPhase.Running, Greeting));
        var lane = new LaneKey(id, 0);
        var bytes = Encoding.UTF8.GetBytes(new string('a', longText));
        for (uint sequence = 1; sequence <= events; sequence++)
        {
            await Assert.That(observer.Accept(id, sequence)).IsTrue();
            observer.OnText(lane, OutputChannel.Answer, bytes);
        }

        await Assert.That(observer.Accept(Guid.NewGuid(), events + 1U)).IsFalse();
        await Assert.That(observer.Accept(id, 1)).IsFalse();
        observer.OnText(lane, OutputChannel.Reasoning, "private"u8);
        var snapshot = observer.Snapshot();
        await Assert.That(snapshot.Truncated).IsTrue();
        await Assert.That(snapshot.History.Length).IsEqualTo(retainedEvents);
        await Assert.That(snapshot.Answer.Length).IsEqualTo(answerLimit);
        await Assert.That(snapshot.History[^1].Sequence).IsEqualTo((uint)events);
        await Assert.That(snapshot.Answer.Contains("private", StringComparison.Ordinal)).IsFalse();
        await Assert.That(static () => TaskThread.Parse([Show, Identifier, Guid.Empty.ToString()])).Throws<ArgumentException>();
        await Assert.That(static () => TaskThread.Parse(["list", "unexpected"])).Throws<ArgumentException>();
    }
}
