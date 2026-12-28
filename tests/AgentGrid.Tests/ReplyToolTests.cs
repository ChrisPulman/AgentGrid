// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Memory;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks authenticated one-shot shared tool invocation and denial.</summary>
internal sealed class ReplyToolTests
{
    /// <summary>Configured test server.</summary>
    private const string ServerName = "review";

    /// <summary>JSON-RPC error property.</summary>
    private const string ErrorProperty = "error";

    /// <summary>Reviewed granted invocation.</summary>
    private const string Call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{}}}""";

    /// <summary>An approved paired Master receives the complete tool result.</summary>
    /// <returns>The real paired exchange.</returns>
    [Test]
    internal async Task InvokesConfiguredTool()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        await using var upstream = MemoryBridge.Start(static (request, _) => Task.FromResult(Respond(request)));
        var project = Install(node, upstream.Endpoint);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var response = await ReplyToolClient.CallAsync(node.Endpoint, project, string.Empty, ServerName, Call, deadline.Token);
        using var document = JsonDocument.Parse(response);
        await Assert.That(document.RootElement.GetProperty("result").GetProperty("content").GetArrayLength()).IsEqualTo(0);
        await Assert.That(document.RootElement.GetProperty("id").GetInt32()).IsEqualTo(1);
    }

    /// <summary>Pairing alone cannot invoke configured tools.</summary>
    /// <returns>The denied real paired exchange.</returns>
    [Test]
    internal async Task RequiresOwnerConsent()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var response = await ReplyToolClient.CallAsync(node.Endpoint, Guid.NewGuid(), string.Empty, ServerName, Call, deadline.Token);
        using var document = JsonDocument.Parse(response);
        await Assert.That(document.RootElement.TryGetProperty(ErrorProperty, out _)).IsTrue();
    }

    /// <summary>Unknown device credentials fail before invocation.</summary>
    /// <returns>The rejected authentication.</returns>
    [Test]
    internal async Task RequiresPairing()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await Assert.That(() => ReplyToolClient.CallAsync(node.Endpoint with { Token = Secrets.CreateToken() }, Guid.NewGuid(), string.Empty, ServerName, Call, deadline.Token)).Throws<IOException>();
    }

    /// <summary>Managed settings can prohibit interactive shared-tool access.</summary>
    /// <returns>The denied paired invocation without upstream traffic.</returns>
    [Test]
    internal async Task RequiresManagedToolPermission()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        var managed = Directory.CreateDirectory(Path.Combine(node.Folder, "managed"));
        await File.WriteAllTextAsync(Path.Combine(managed.FullName, "machine.json"), """{"allowSharedTools":false,"locked":["allowSharedTools"]}""");
        var calls = 0;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            calls++;
            return Task.FromResult(Respond(request));
        });
        var project = Install(node, upstream.Endpoint);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var response = await ReplyToolClient.CallAsync(node.Endpoint, project, string.Empty, ServerName, Call, deadline.Token);
        using var document = JsonDocument.Parse(response);
        await Assert.That(document.RootElement.TryGetProperty(ErrorProperty, out _)).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Unreviewed protocol surfaces never reach the configured endpoint.</summary>
    /// <param name="request">Invalid tool request.</param>
    /// <returns>The denied invocation.</returns>
    [Test]
    [Arguments("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""")]
    [Arguments("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"other","arguments":{}}}""")]
    [Arguments("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{},"_meta":{}}}""")]
    [Arguments("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{"x":1,"x":2}}}""")]
    [Arguments("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":[]}}""")]
    internal async Task RejectsProtocolEscapes(string request)
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        var calls = 0;
        await using var upstream = MemoryBridge.Start((value, _) =>
        {
            calls++;
            return Task.FromResult(Respond(value));
        });
        var project = Install(node, upstream.Endpoint);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var response = await ReplyToolClient.CallAsync(node.Endpoint, project, string.Empty, ServerName, request, deadline.Token);
        using var document = JsonDocument.Parse(response);
        await Assert.That(document.RootElement.TryGetProperty(ErrorProperty, out _)).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Consent revoked during invocation suppresses returned content.</summary>
    /// <returns>The denied response.</returns>
    [Test]
    internal async Task RechecksConsentAfterInvocation()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            if (request.GetProperty("method").GetString() == "tools/call")
            {
                SharedToolManager.Consent.Set(node.Folder, string.Empty, false);
            }

            return Task.FromResult(Respond(request));
        });
        var project = Install(node, upstream.Endpoint);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var response = await ReplyToolClient.CallAsync(node.Endpoint, project, string.Empty, ServerName, Call, deadline.Token);
        using var document = JsonDocument.Parse(response);
        await Assert.That(document.RootElement.TryGetProperty(ErrorProperty, out _)).IsTrue();
    }

    /// <summary>Registers an existing configured server under the paired owner.</summary>
    /// <param name="node">Isolated paired node.</param>
    /// <param name="url">Test upstream endpoint.</param>
    /// <returns>The saved project identity.</returns>
    private static Guid Install(TestNode node, string url)
    {
        var project = Guid.NewGuid();
        var item = new SharedTool(ServerName, "1", url, string.Empty, string.Empty, ["first"], Guid.NewGuid());
        new SharedToolStore(node.Folder).Apply(project, Secrets.Hash(node.Endpoint.Token), "install", item, Guid.Empty);
        return project;
    }

    /// <summary>Responds to the bounded stateless initialization and invocation.</summary>
    /// <param name="request">Incoming MCP request.</param>
    /// <returns>The full JSON-RPC response.</returns>
    private static string Respond(JsonElement request) => request.GetProperty("method").GetString() switch
    {
        "initialize" => """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26","capabilities":{"tools":{}}}}""",
        "notifications/initialized" => string.Empty,
        _ => """{"jsonrpc":"2.0","id":1,"result":{"content":[]}}""",
    };
}
