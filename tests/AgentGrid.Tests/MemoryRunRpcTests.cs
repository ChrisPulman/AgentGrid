// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Tests;

/// <summary>Tests the private worker to leader memory channel.</summary>
internal sealed class MemoryRunRpcTests
{
    /// <summary>Expected owner value.</summary>
    private const string OwnerValue = "owner";

    /// <summary>Expected search value.</summary>
    private const string SearchValue = "search";

    /// <summary>Expected private value.</summary>
    private const string PrivateValue = "private";

    /// <summary>Expected correct value.</summary>
    private const string CorrectValue = "correct";

    /// <summary>Only the original credential on its current connection may answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PrivateAnswersRequireOwnerAndConnection()
    {
        using var worker = new RunExecution(Request(), TimeProvider.System);
        using var owner = new FrameSender(new MemoryStream());
        using var other = new FrameSender(new MemoryStream());
        worker.AttachMemory(OwnerValue, owner);
        var pending = worker.MemoryCallAsync(SearchValue, PrivateValue, CancellationToken.None);
        const int number = int.MaxValue - 1;
        worker.AttachMemory("other", other);
        await Assert.That(worker.ResolveMemory("other", other, number, new(true, ["wrong"]))).IsTrue();
        await Assert.That(pending.IsCompleted).IsFalse();
        await Assert.That(worker.ResolveMemory(OwnerValue, other, number, new(true, ["wrong"]))).IsTrue();
        await Assert.That(pending.IsCompleted).IsFalse();
        _ = worker.ResolveMemory(OwnerValue, owner, number, new(true, [CorrectValue]));
        await Assert.That(await pending).IsEqualTo(CorrectValue);
        _ = worker.ResolveMemory(OwnerValue, owner, number, new(true, ["replay"]));
        await Assert.That(await pending).IsEqualTo(CorrectValue);
    }

    /// <summary>The original credential may move to a replacement connection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReattachmentRejectsOldConnection()
    {
        using var worker = new RunExecution(Request(), TimeProvider.System);
        using var original = new FrameSender(new MemoryStream());
        using var replacement = new FrameSender(new MemoryStream());
        worker.AttachMemory(OwnerValue, original);
        worker.AttachMemory(OwnerValue, replacement);
        var pending = worker.MemoryCallAsync(SearchValue, PrivateValue, CancellationToken.None);
        _ = worker.ResolveMemory(OwnerValue, original, int.MaxValue - 1, new(true, ["old"]));
        await Assert.That(pending.IsCompleted).IsFalse();
        _ = worker.ResolveMemory(OwnerValue, replacement, int.MaxValue - 1, new(true, ["new"]));
        await Assert.That(await pending).IsEqualTo("new");
    }

    /// <summary>Private calls bypass approvals and duplicate requests cannot repeat a write.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PrivateQuestionBypassesLogAndRejectsReplay()
    {
        var request = Request();
        using var log = new RunLog(request.TaskId);
        var calls = 0;
        using var remote = new RemoteRun(request, log, 0, TimeProvider.System) { MemoryCall = CountCall };
        Task<string> CountCall(string operation, string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls++;
            return Task.FromResult($"{operation}:{text}");
        }

        var question = new RunQuestion(new(string.Empty, string.Empty), []) { MemoryOperation = "add", MemoryText = PrivateValue };
        var answer = await remote.AskAsync(int.MaxValue - 1, question);
        await Assert.That(answer.GetText(0)).IsEqualTo("add:private");
        await Assert.That((await remote.AskAsync(int.MaxValue - 1, question)).IsAllowed).IsFalse();
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(log.Phase == RunPhase.AwaitingApproval).IsFalse();
    }

    /// <summary>Private operations require a reserved request identifier.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PrivateQuestionRejectsPublicIdentifier()
    {
        var request = Request();
        using var log = new RunLog(request.TaskId);
        var calls = 0;
        using var remote = new RemoteRun(request, log, 0, TimeProvider.System) { MemoryCall = CountCall };
        Task<string> CountCall(string operation, string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls++;
            return Task.FromResult($"{operation}:{text}");
        }

        var question = new RunQuestion(new(string.Empty, string.Empty), []) { MemoryOperation = "add", MemoryText = PrivateValue };
        await Assert.That((await remote.AskAsync(1, question)).IsAllowed).IsFalse();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(log.Phase == RunPhase.AwaitingApproval).IsFalse();
        var malformed = question with { MemoryOperation = string.Empty };
        await Assert.That((await remote.AskAsync(1, malformed)).IsAllowed).IsFalse();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(log.Phase == RunPhase.AwaitingApproval).IsFalse();
    }

    /// <summary>Private fields cannot be turned into logged approval events.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PrivateQuestionCannotEnterApprovalLog()
    {
        using var log = new RunLog(Guid.NewGuid());
        var question = new RunQuestion(new(string.Empty, string.Empty), []) { MemoryOperation = SearchValue, MemoryText = PrivateValue };
        var answer = await log.AskAsync(0, question, out var number);
        await Assert.That(answer.IsAllowed).IsFalse();
        await Assert.That(number).IsEqualTo(0);
        await Assert.That(question.ToString().Contains(PrivateValue, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Creates a distinct worker run request.</summary>
    /// <returns>The request.</returns>
    private static RunRequest Request() => new(Guid.NewGuid(), "agent", "worker", string.Empty, string.Empty, default, string.Empty, string.Empty, string.Empty, string.Empty, Guid.NewGuid(), 0);
}
