// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the bounded structured memory response boundary.</summary>
internal sealed class SharedMemoryTurnTests
{
    /// <summary>Accepts an authorized structured operation.</summary>
    /// <param name="action">The requested operation.</param>
    /// <param name="canWrite">Whether the leader permits writes.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("recall", false)]
    [Arguments("remember", true)]
    internal async Task AcceptsAuthorizedEnvelope(string action, bool canWrite)
    {
        var answer = $$"""{"agentGridMemory":"turn","operation":"{{action}}","text":"project fact"}""";
        await Assert.That(SharedMemoryTurn.TryRead(answer, "turn", canWrite, out var operation, out var text)).IsTrue();
        await Assert.That(operation).IsEqualTo(action);
        await Assert.That(text).IsEqualTo("project fact");
    }

    /// <summary>Rejects replayed, malformed, embedded and unauthorized operations.</summary>
    /// <param name="answer">The untrusted provider answer.</param>
    /// <returns>The assertion task.</returns>
    [Test]
    [Arguments("{\"agentGridMemory\":\"other\",\"operation\":\"recall\",\"text\":\"fact\"}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"remember\",\"text\":\"fact\"}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"delete\",\"text\":\"fact\"}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"fact\",\"permission\":\"Full\"}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":42}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"  \"}")]
    [Arguments("Example: {\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"fact\"}")]
    [Arguments("{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"fact\"")]
    [Arguments("[]")]
    internal async Task RejectsUntrustedEnvelope(string answer) =>
        await Assert.That(SharedMemoryTurn.TryRead(answer, "turn", false, out _, out _)).IsFalse();

    /// <summary>Does not parse oversized provider output as a memory command.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task RejectsOversizedEnvelope()
    {
        var answer = $$"""{"agentGridMemory":"turn","operation":"remember","text":"{{new string('x', SharedMemoryTurn.MaximumText)}}"}""";
        await Assert.That(SharedMemoryTurn.TryRead(answer, "turn", true, out _, out _)).IsFalse();
    }

    /// <summary>A cloud body is executable only for its current job challenge and granted write policy.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task CloudReplyIsBoundToCurrentJobAndPermission()
    {
        const string body = """{"agentGridMemory":"job-one","operation":"remember","text":"approved factual result"}""";
        var inner = new RecordingSink(true);
        var original = new SharedMemoryTurn.MemorySink(inner, "job-one", true);
        var anotherJob = new SharedMemoryTurn.MemorySink(inner, "job-two", true);
        var readOnly = new SharedMemoryTurn.MemorySink(inner, "job-one");
        await Assert.That(original.IsMemoryReply(body)).IsTrue();
        await Assert.That(anotherJob.IsMemoryReply(body)).IsFalse();
        await Assert.That(readOnly.IsMemoryReply(body)).IsFalse();
        await Assert.That(original.IsMemoryReply($"Quoted body: {body}")).IsFalse();
    }

    /// <summary>Retains protocol answers privately, including fragmented UTF-8 characters.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task WithholdsProtocolAnswerUntilClassified()
    {
        var inner = new RecordingSink(true);
        var capture = new SharedMemoryTurn.MemorySink(inner);
        const string envelope = "{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"café\"}";
        var bytes = "{\"agentGridMemory\":\"turn\",\"operation\":\"recall\",\"text\":\"café\"}"u8.ToArray();
        foreach (var value in bytes)
        {
            capture.Text(OutputChannel.Answer, new byte[] { value });
        }

        await Assert.That(inner.Answer.Length).IsEqualTo(0);
        await Assert.That(capture.Answer).IsEqualTo(envelope);
        await Assert.That(SharedMemoryTurn.TryRead(capture.Answer, "turn", false, out _, out _)).IsTrue();
    }

    /// <summary>Publishes ordinary answers exactly once after classification.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task PublishesOrdinaryAnswerAfterClassification()
    {
        var inner = new RecordingSink(true);
        var capture = new SharedMemoryTurn.MemorySink(inner);
        capture.Text(OutputChannel.Answer, "A normal answer."u8);
        await Assert.That(inner.Answer.Length).IsEqualTo(0);
        await Assert.That(SharedMemoryTurn.TryRead(capture.Answer, "turn", false, out _, out _)).IsFalse();
        capture.Publish();
        capture.Publish();
        await Assert.That(inner.Answer.ToString()).IsEqualTo("A normal answer.");
    }

    /// <summary>Streams oversized ordinary responses without truncation or unbounded capture.</summary>
    /// <returns>The assertion task.</returns>
    [Test]
    internal async Task PreservesOversizedOrdinaryAnswer()
    {
        const int maximumUtf8Width = 4;
        var answer = new string('x', (SharedMemoryTurn.MaximumText * maximumUtf8Width) + 1);
        var inner = new RecordingSink(true);
        var capture = new SharedMemoryTurn.MemorySink(inner);
        capture.Text(OutputChannel.Answer, "prefix"u8);
        capture.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(answer));
        capture.Text(OutputChannel.Answer, "suffix"u8);
        capture.Publish();
        await Assert.That(capture.Answer).IsEqualTo(string.Empty);
        await Assert.That(inner.Answer.ToString()).IsEqualTo($"prefix{answer}suffix");
    }
}
