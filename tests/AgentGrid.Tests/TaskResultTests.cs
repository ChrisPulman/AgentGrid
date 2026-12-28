// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks schema results through real TLS replay and bounded main lane observation.</summary>
internal sealed class TaskResultTests
{
    /// <summary>The test deadline.</summary>
    private const int DeadlineSeconds = 20;

    /// <summary>The schema filename.</summary>
    private const string SchemaFile = "result-schema.json";

    /// <summary>The integer result schema.</summary>
    private const string ObjectSchema = """{"type":"object","properties":{"count":{"type":"integer","minimum":1}},"required":["count"],"additionalProperties":false}""";

    /// <summary>The valid result.</summary>
    private const string ValidAnswer = """{"count":2}""";

    /// <summary>Replaying a completed task validates its actual answer without submitting again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CompletedResultOverTls()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        var id = Guid.NewGuid();
        var options = new TaskOptions(TaskOptions.Submit, id, master.Catalog[0].Id, node.Folder, PermissionLevel.ReadOnly);
        await using var output = new StringWriter();
        _ = await TaskAutomation.RunAsync(node.Endpoint, options, ValidAnswer, output, deadline.Token);
        _ = master.Link.AttachRun(id, 0);
        await master.ReachAsync(id, RunPhase.Completed);
        var path = Path.Combine(node.Folder, SchemaFile);
        await File.WriteAllTextAsync(path, ObjectSchema, deadline.Token);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskResult.RunAsync(node.Endpoint, id, path, output, deadline.Token)).IsEqualTo(0);
        using var result = JsonDocument.Parse(output.ToString());
        const int expectedCount = 2;
        await Assert.That(result.RootElement.GetProperty("value").GetProperty("count").GetInt32()).IsEqualTo(expectedCount);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
        _ = output.GetStringBuilder().Clear();
        await File.WriteAllTextAsync(path, """{"type":"string"}""", deadline.Token);
        await Assert.That(await TaskResult.RunAsync(node.Endpoint, id, path, output, deadline.Token)).IsEqualTo(TaskResult.Invalid);
        await Assert.That(output.ToString()).Contains("invalid_result");
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskResult.RunAsync(node.Endpoint, Guid.NewGuid(), path, output, deadline.Token)).IsEqualTo(TaskExit.Unknown);
    }

    /// <summary>Unsupported validation rules fail before an unavailable host can be contacted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnsupportedSchemaRejectedBeforeConnect()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        var path = Path.Combine(node.Folder, SchemaFile);
        await File.WriteAllTextAsync(path, """{"$ref":"https://example.invalid/schema"}""", deadline.Token);
        await using var output = new StringWriter();
        await Assert.That(async () => await TaskResult.RunAsync(node.Endpoint with { Token = "invalid" }, Guid.NewGuid(), path, output, deadline.Token)).Throws<ArgumentException>();
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Nested objects, arrays, scalar bounds and Unicode strings have their declared semantics.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SchemaAssertions()
    {
        await CheckAsync(ObjectSchema, ValidAnswer, true);
        await CheckAsync(ObjectSchema, """{"count":1.1}""", false);
        await CheckAsync(ObjectSchema, """{"count":0}""", false);
        await CheckAsync(ObjectSchema, """{"count":2,"extra":true}""", false);
        await CheckAsync(ObjectSchema, "{}", false);
        await CheckAsync(ObjectSchema, """{"count":2,"count":3}""", false);
        const string array = """{"type":"array","minItems":1,"maxItems":2,"items":{"enum":["a","b"]}}""";
        await CheckAsync(array, """["a","b"]""", true);
        await CheckAsync(array, "[]", false);
        await CheckAsync(array, """["c"]""", false);
        await CheckAsync("""{"type":"string","minLength":1,"maxLength":1}""", "\"😀\"", true);
        await CheckAsync("""{"type":"object","additionalProperties":{"type":"boolean"}}""", """{"flag":1}""", false);
        await CheckAsync("""{"const":{"x":1,"y":2}}""", """{"y":2,"x":1}""", true);
        await CheckAsync("false", "null", false);
        await CheckAsync("true", "null", true);
    }

    /// <summary>Malformed and unknown schema assertions cannot silently weaken validation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MalformedSchemas()
    {
        string[] rejected =
        [
            """{"type":"unsupported"}""",
            """{"type":"string","pattern":".*"}""",
            """{"required":["x","x"]}""",
            """{"properties":{"x":true,"x":false}}""",
            """{"minItems":-1}""",
            """{"items":null}""",
            """{"type":"string","type":"object"}""",
            """{"additionalProperties":1}""",
        ];
        foreach (var text in rejected)
        {
            using var schema = JsonDocument.Parse(text);
            await Assert.That(() => TaskResultSchema.Require(schema.RootElement)).Throws<ArgumentException>();
        }
    }

    /// <summary>UTF-8 chunks are joined as bytes so a split Unicode character remains valid JSON.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnicodeChunks()
    {
        var id = Guid.NewGuid();
        var observer = new TaskResultObserver(id);
        var lane = new LaneKey(id, 0);
        const int split = 2;
        var bytes = "\"😀\""u8;
        observer.OnPhase(lane, new(RunPhase.Completed));
        observer.OnText(lane, OutputChannel.Answer, bytes[..split]);
        observer.OnText(lane, OutputChannel.Answer, bytes[split..]);
        using var schema = JsonDocument.Parse("""{"type":"string","maxLength":1}""");
        await using var output = new StringWriter();
        await Assert.That(await TaskResult.WriteAsync(id, observer, schema.RootElement, output, default)).IsEqualTo(0);
        using var result = JsonDocument.Parse(output.ToString());
        await Assert.That(result.RootElement.GetProperty("value").GetString()).IsEqualTo("😀");
    }

    /// <summary>Only main lane answers form the result and replay deduplication is monotonic.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BoundedMainLane()
    {
        var id = Guid.NewGuid();
        var observer = new TaskResultObserver(id);
        var main = new LaneKey(id, 0);
        observer.OnPhase(main, new(RunPhase.Completed));
        observer.OnText(new(id, 1), OutputChannel.Answer, "untrusted"u8);
        observer.OnText(main, OutputChannel.Reasoning, "private"u8);
        observer.OnText(main, OutputChannel.Answer, """{"count":2}"""u8);
        await Assert.That(Encoding.UTF8.GetString(observer.Answer.Span)).IsEqualTo(ValidAnswer);
        await Assert.That(observer.Accept(id, 1)).IsTrue();
        await Assert.That(observer.Accept(id, 1)).IsFalse();
        const uint next = 2;
        await Assert.That(observer.Accept(Guid.NewGuid(), next)).IsFalse();
        observer.OnText(main, OutputChannel.Answer, new byte[TaskResultObserver.MaximumBytes]);
        await Assert.That(observer.Answer.IsEmpty).IsTrue();
        observer.OnText(main, OutputChannel.Answer, "{}"u8);
        await Assert.That(observer.Answer.IsEmpty).IsTrue();
    }

    /// <summary>Incomplete and malformed answers never receive a success envelope.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IncompleteAndMalformedResults()
    {
        var id = Guid.NewGuid();
        var observer = new TaskResultObserver(id);
        var lane = new LaneKey(id, 0);
        using var schema = JsonDocument.Parse("true");
        await using var output = new StringWriter();
        observer.OnPhase(lane, new(RunPhase.AwaitingApproval));
        await Assert.That(await TaskResult.WriteAsync(id, observer, schema.RootElement, output, default)).IsEqualTo(TaskExit.Question);
        observer.OnPhase(lane, new(RunPhase.Completed));
        observer.OnText(lane, OutputChannel.Answer, "```json\n{}\n```"u8);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskResult.WriteAsync(id, observer, schema.RootElement, output, default)).IsEqualTo(TaskResult.Invalid);
        await Assert.That(output.ToString()).DoesNotContain("```json");
    }

    /// <summary>Checks one schema and instance pair.</summary>
    /// <param name="schemaText">The schema JSON.</param>
    /// <param name="instance">The instance JSON.</param>
    /// <param name="expected">The match expectation.</param>
    /// <returns>The assertion.</returns>
    private static async Task CheckAsync(string schemaText, string instance, bool expected)
    {
        using var schema = JsonDocument.Parse(schemaText);
        using var value = JsonDocument.Parse(instance);
        TaskResultSchema.Require(schema.RootElement);
        await Assert.That(TaskResultSchema.UniqueObjects(value.RootElement) && TaskResultSchema.Matches(schema.RootElement, value.RootElement)).IsEqualTo(expected);
    }
}
