// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Node;

namespace AgentGrid.Tests;

/// <summary>Checks the MCP lifecycle, permission filtering and bounded framing.</summary>
internal sealed class McpProtocolTests
{
    /// <summary>Permission query.</summary>
    private const string Capability = "capabilities";

    /// <summary>Latest protocol handshake.</summary>
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}} }""";

    /// <summary>Client readiness notification.</summary>
    private const string Ready = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";

    /// <summary>Tool enumeration request.</summary>
    private const string List = """{"jsonrpc":"2.0","id":"list","method":"tools/list"}""";

    /// <summary>Read-only client capabilities.</summary>
    private const string ReadOnly = """["projects_list","tasks_events"]""";

    /// <summary>JSON-RPC result field.</summary>
    private const string Result = "result";

    /// <summary>JSON-RPC error field.</summary>
    private const string Error = "error";

    /// <summary>Negotiates an older version and publishes only current permitted tools.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ReadOnlyHandshake()
    {
        var input = string.Join('\n', Initialize.Replace("2025-11-25", "2025-06-18", StringComparison.Ordinal), Ready, List);
        var replies = await RunAsync(input);
        const int expectedReplies = 2;
        await Assert.That(replies.Length).IsEqualTo(expectedReplies);
        await Assert.That(replies[0].GetProperty(Result).GetProperty("protocolVersion").GetString()).IsEqualTo("2025-06-18");
        var tools = replies[1].GetProperty(Result).GetProperty("tools");
        await Assert.That(tools.GetArrayLength()).IsEqualTo(expectedReplies);
        await Assert.That(tools[0].GetProperty("name").GetString()).IsEqualTo("projects_list");
        await Assert.That(tools[0].GetProperty("inputSchema").GetProperty("additionalProperties").GetBoolean()).IsFalse();
        await Assert.That(tools[1].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()).IsTrue();
    }

    /// <summary>A client cannot invoke a tool that disappeared from its capabilities.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DeniedToolDoesNotDispatch()
    {
        var project = Guid.NewGuid();
        var order = Guid.NewGuid();
        var call = $$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"tasks_launch","arguments":{"projectId":"{{{project}}}","requestId":"{{{order}}}","prompt":"Review"}} }""";
        var invoked = false;
        var replies = await RunAsync(string.Join('\n', Initialize, Ready, call), (name, _, _) =>
        {
            invoked |= name != Capability;
            return Task.FromResult(ReadOnly);
        });
        await Assert.That(invoked).IsFalse();
        await Assert.That(replies[^1].GetProperty(Result).GetProperty("isError").GetBoolean()).IsTrue();
    }

    /// <summary>Malformed and oversized frames fail without losing the following message.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task InvalidFramesRemainBounded()
    {
        const int maximumLine = 256 * 1024;
        var oversized = new string('x', maximumLine + 1);
        const string duplicate = """{"jsonrpc":"2.0","id":3,"id":4,"method":"ping"}""";
        const string ping = """{"jsonrpc":"2.0","id":"alive","method":"ping"}""";
        var replies = await RunAsync(string.Join('\n', "{", oversized, duplicate, ping));
        const int expectedReplies = 4;
        await Assert.That(replies.Length).IsEqualTo(expectedReplies);
        await Assert.That(replies[0].TryGetProperty(Error, out _)).IsTrue();
        await Assert.That(replies[1].TryGetProperty(Error, out _)).IsTrue();
        await Assert.That(replies[2].TryGetProperty(Error, out _)).IsTrue();
        await Assert.That(replies[^1].GetProperty("id").GetString()).IsEqualTo("alive");
    }

    /// <summary>Tool execution preserves JSON escaping and sanitizes dispatcher failures.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ToolFailuresHidePrivateDetails()
    {
        const string call = """{"jsonrpc":"2.0","id":"read","method":"tools/call","params":{"name":"projects_list","arguments":{}}}""";
        const string privateText = "private-owner-token";
        var replies = await RunAsync(string.Join('\n', Initialize, Ready, call), static (name, _, _) =>
            name == Capability ? Task.FromResult(ReadOnly) : throw new InvalidOperationException(privateText));
        await Assert.That(replies[^1].GetProperty(Result).GetProperty("isError").GetBoolean()).IsTrue();
        await Assert.That(replies[^1].GetRawText()).DoesNotContain(privateText);
        const string answer = "{\"project\":\"line\\nbreak\"}";
        replies = await RunAsync(string.Join('\n', Initialize, Ready, call), static (name, _, _) => Task.FromResult(name == Capability ? ReadOnly : answer));
        await Assert.That(replies[^1].GetProperty(Result).GetProperty("content")[0].GetProperty("text").GetString()).IsEqualTo(answer);
    }

    /// <summary>Methods require readiness and mutations reject extra control fields.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RequiresReadyAndExactArguments()
    {
        var replies = await RunAsync(string.Join('\n', Initialize, List));
        await Assert.That(replies[^1].TryGetProperty(Error, out _)).IsTrue();
        var task = Guid.NewGuid();
        var call = $$$"""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"tasks_events","arguments":{"taskId":"{{{task}}}","after":0,"permission":"Full"}} }""";
        replies = await RunAsync(string.Join('\n', Initialize, Ready, call));
        await Assert.That(replies[^1].TryGetProperty(Error, out _)).IsTrue();
    }

    /// <summary>Runs an isolated in-memory MCP client and detaches its JSON replies.</summary>
    /// <param name="input">Newline messages.</param>
    /// <param name="invoke">Optional client dispatcher.</param>
    /// <returns>Cloned response values.</returns>
    private static async Task<JsonElement[]> RunAsync(string input, Func<string, string, CancellationToken, Task<string>>? invoke = null)
    {
        using var reader = new StringReader(input);
        await using var writer = new StringWriter();
        _ = await McpProtocol.RunAsync(reader, writer, invoke ?? (static (_, _, _) => Task.FromResult(ReadOnly)), CancellationToken.None);
        var messages = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var replies = new JsonElement[messages.Length];
        for (var index = 0; index < messages.Length; index++)
        {
            using var document = JsonDocument.Parse(messages[index]);
            replies[index] = document.RootElement.Clone();
        }

        return replies;
    }
}
