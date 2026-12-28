// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies explicit approval access and stale response rejection.</summary>
internal sealed class TaskApprovalTests
{
    /// <summary>The bounded live operation deadline.</summary>
    private const int DeadlineSeconds = 15;

    /// <summary>The explicit resolution operation.</summary>
    private const string Resolve = "resolve";

    /// <summary>The task option.</summary>
    private const string Id = "--id";

    /// <summary>The question option.</summary>
    private const string Question = "--question";

    /// <summary>The inspected sequence option.</summary>
    private const string Sequence = "--sequence";

    /// <summary>The explicit decision option.</summary>
    private const string Allow = "--allow";

    /// <summary>Ordinary credentials do not implicitly enable approval responses.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RequiresSeparateConfiguration()
    {
        using var folder = new TestFolder();
        var ordinary = Path.Combine(folder.Path, "tasks.json");
        var approval = Path.Combine(folder.Path, "approvals.json");
        await Assert.That(() => TaskApproval.RequireConfig(null, ordinary)).Throws<ArgumentException>();
        await Assert.That(() => TaskApproval.RequireConfig(ordinary, ordinary)).Throws<ArgumentException>();
        await Assert.That(() => TaskApproval.RequireConfig("relative.json", ordinary)).Throws<ArgumentException>();
        await Assert.That(TaskApproval.RequireConfig(approval, ordinary)).IsEqualTo(approval);
    }

    /// <summary>Approval flags are explicit and cannot use the steering message question number.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RejectsIncompleteResponse()
    {
        var id = Guid.NewGuid().ToString();
        await Assert.That(() => TaskApprovalOptions.Parse([Resolve, Id, id])).Throws<ArgumentException>();
        await Assert.That(() => TaskApprovalOptions.Parse([Resolve, Id, id, Question, "0", Sequence, "1", Allow, "true"])).Throws<ArgumentException>();
        await Assert.That(() => TaskApprovalOptions.Parse([Resolve, Id, id, Question, "1", Sequence, "1", Allow, "false", "--text", "unexpected"])).Throws<ArgumentException>();
    }

    /// <summary>A response requires the current event sequence and exactly one pending question.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RejectsChangedOrResolvedQuestion()
    {
        var id = Guid.NewGuid();
        var observer = new TaskObservation(id, null);
        observer.OnRuns([new(id, false, Guid.NewGuid(), 0, RunPhase.AwaitingApproval, "request")]);
        const int question = 7;
        const int other = 8;
        const uint sequence = 4;
        _ = observer.Accept(id, sequence);
        observer.OnApproval(new(id, 0), question, new(new("Write", "file"), []));
        var options = new TaskApprovalOptions(id, question, sequence, true, string.Empty);
        await Assert.That(TaskApproval.IsCurrent(observer, options)).IsTrue();
        await Assert.That(TaskApproval.IsCurrent(observer, options with { Sequence = sequence - 1 })).IsFalse();
        observer.OnApproval(new(id, 1), other, new(new("Other", "file"), []));
        await Assert.That(TaskApproval.IsCurrent(observer, options)).IsFalse();
        observer.OnApprovalResolved(new(id, 1), other, RunAnswer.Declined);
        observer.OnApprovalResolved(new(id, 0), question, RunAnswer.Declined);
        await Assert.That(TaskApproval.IsCurrent(observer, options)).IsFalse();
    }

    /// <summary>An inspected TLS question resolves once and a repeated stale response is rejected.</summary>
    /// <returns>The live checks.</returns>
    [Test]
    internal async Task ResolvesPendingQuestionOverTls()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var output = new StringWriter();
        var options = new TaskOptions(TaskOptions.Submit, Guid.NewGuid(), master.Catalog[0].Id, node.Folder, PermissionLevel.Supervised);
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, FakeDriver.AskPrompt, output, timeout.Token);
        _ = master.Link.AttachRun(options.Id, 0);
        await master.ReachAsync(options.Id, RunPhase.AwaitingApproval);
        _ = output.GetStringBuilder().Clear();
        _ = await TaskAutomation.RunAsync(node.Endpoint, options with { Action = "status" }, string.Empty, output, timeout.Token);
        using var snapshot = JsonDocument.Parse(output.ToString());
        var root = snapshot.RootElement;
        var response = new TaskApprovalOptions(options.Id, root.GetProperty("questions")[0].GetProperty("approvalId").GetInt32(), root.GetProperty("sequence").GetUInt32(), false, string.Empty);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskApproval.RunAsync(node.Endpoint, response, output, timeout.Token)).IsEqualTo(0);
        await master.ReachAsync(options.Id, RunPhase.Completed);
        _ = output.GetStringBuilder().Clear();
        _ = await TaskAutomation.RunAsync(node.Endpoint, options with { Action = "status" }, string.Empty, output, timeout.Token);
        using var completed = JsonDocument.Parse(output.ToString());
        await Assert.That(completed.RootElement.GetProperty("answer").GetString()).IsEqualTo("denied");
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskApproval.RunAsync(node.Endpoint, response, output, timeout.Token)).IsEqualTo(1);
        using var stale = JsonDocument.Parse(output.ToString());
        await Assert.That(stale.RootElement.GetProperty("type").GetString()).IsEqualTo("stale");
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
    }
}
