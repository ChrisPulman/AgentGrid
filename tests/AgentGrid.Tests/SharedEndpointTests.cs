// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Memory;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks endpoint discovery and per-run capability grants.</summary>
internal sealed class SharedEndpointTests
{
    /// <summary>Test result identifier.</summary>
    private const string ResultName = "result";

    /// <summary>Test error identifier.</summary>
    private const string ErrorName = "error";

    /// <summary>Test first identifier.</summary>
    private const string FirstName = "first";

    /// <summary>Expected pair size.</summary>
    private const int PairSize = 2;

    /// <summary>Shared test transport.</summary>
    private static readonly HttpClient _client = new();

    /// <summary>Upstream discovery cannot advertise unapproved tools through the capability.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProxyFiltersToolListing()
    {
        await using var upstream = MemoryBridge.Start(static (request, _) => Task.FromResult(Respond(request)));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["second"], static () => true);
        using var response = await PostAsync(proxy.Endpoint, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        await Assert.That(response.RootElement.GetProperty(ResultName).GetProperty("tools").GetArrayLength()).IsEqualTo(0);
        await Assert.That(response.RootElement.GetProperty(ResultName).GetProperty("nextCursor").GetString()).IsEqualTo("next");
    }

    /// <summary>Reflected bearer credentials are removed from downstream responses.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProxyRejectsReflectedCredential()
    {
        await using var upstream = MemoryBridge.Start(static (_, _) => Task.FromResult(
            """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"test-secret"}]}}"""));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, "test-secret", [FirstName], static () => true);
        using var response = await PostAsync(
            proxy.Endpoint,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{}}}""");
        await Assert.That(response.RootElement.TryGetProperty(ErrorName, out _)).IsTrue();
        await Assert.That(response.RootElement.GetRawText().Contains("test-secret", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Discovery follows continuation cursors without losing tool names.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProbeReadsEveryPage()
    {
        await using var upstream = MemoryBridge.Start(static (request, _) => Task.FromResult(Respond(request)));
        var tools = await SharedEndpoint.ProbeAsync(upstream.Endpoint, string.Empty, CancellationToken.None);
        await Assert.That(tools.Length).IsEqualTo(PairSize);
        await Assert.That(Array.IndexOf(tools, FirstName) >= 0).IsTrue();
        await Assert.That(Array.IndexOf(tools, "second") >= 0).IsTrue();
    }

    /// <summary>Duplicate discovery entries fail instead of silently changing the grant.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProbeRejectsDuplicateNames()
    {
        await using var upstream = MemoryBridge.Start(static (request, _) => Task.FromResult(
            request.GetProperty("method").GetString() == "tools/list"
                ? """{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"same"},{"name":"same"}]}}"""
                : Respond(request)));
        var failed = false;
        try
        {
            _ = await SharedEndpoint.ProbeAsync(upstream.Endpoint, string.Empty, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
    }

    /// <summary>Unapproved and revoked invocations never reach the upstream endpoint.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProxyRejectsUnapprovedAndRevokedTools()
    {
        var calls = 0;
        var active = true;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            calls++;
            return Task.FromResult(Respond(request));
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, [FirstName], () => active);
        using var denied = await PostAsync(
            proxy.Endpoint,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"second","arguments":{}}}""");
        await Assert.That(denied.RootElement.TryGetProperty(ErrorName, out _)).IsTrue();
        active = false;
        using var revoked = await PostAsync(
            proxy.Endpoint,
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"first","arguments":{}}}""");
        await Assert.That(revoked.RootElement.TryGetProperty(ErrorName, out _)).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Revocation while a call runs suppresses its returned content.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task ProxyRechecksGrantAfterInvocation()
    {
        var active = true;
        await using var upstream = MemoryBridge.Start((_, _) =>
        {
            active = false;
            return Task.FromResult("""{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"private"}]}}""");
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, [FirstName], () => active);
        using var response = await PostAsync(
            proxy.Endpoint,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{}}}""");
        await Assert.That(response.RootElement.TryGetProperty(ErrorName, out _)).IsTrue();
        await Assert.That(response.RootElement.GetRawText().Contains("private", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Checks a paired install, failed update, scoped injection and immediate removal.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RevokesInstalledServer()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        await using var upstream = MemoryBridge.Start(static (request, _) => Task.FromResult(Respond(request)));
        var project = Guid.NewGuid();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var item = new SharedTool("review", "1", upstream.Endpoint, string.Empty, string.Empty, [], Guid.Empty);
        var install = await SharedToolClient.SendAsync(node.Endpoint, new(project, "install", item, Guid.Empty), deadline.Token);
        await Assert.That(install.Success).IsTrue();
        var revision = install.Items[0].Revision;
        var invalid = item with { Credential = $"AGENTGRID_MCP_{Guid.NewGuid():N}" };
        var update = await SharedToolClient.SendAsync(node.Endpoint, new(project, "update", invalid, revision), deadline.Token);
        await Assert.That(update.Success).IsFalse();

        await using var turn = new SharedToolTurn(node.Folder, Secrets.Hash(node.Endpoint.Token));
        var agent = new AgentInstallation("id", AgentKind.Claude, "Claude", "1", string.Empty, [], default);
        var run = new RunRequest(Guid.NewGuid(), "id", string.Empty, string.Empty, string.Empty, PermissionLevel.Full, string.Empty, "base", "task", string.Empty, Guid.NewGuid(), 1)
        { ToolProjectId = project };
        await Assert.That(turn.Prepare(run, agent, true).SharedServers.Count).IsEqualTo(0);
        var url = turn.Prepare(run, agent, false).SharedServers[item.Name];
        const string call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"first","arguments":{}}}""";
        using var before = await PostAsync(url, call);
        await Assert.That(before.RootElement.TryGetProperty(ResultName, out _)).IsTrue();
        var remove = await SharedToolClient.SendAsync(node.Endpoint, new(project, "remove", item, revision), deadline.Token);
        await Assert.That(remove.Success).IsTrue();
        using var after = await PostAsync(url, call);
        await Assert.That(after.RootElement.TryGetProperty(ErrorName, out _)).IsTrue();
    }

    /// <summary>Returns a deterministic paged upstream protocol response.</summary>
    /// <param name="request">The incoming request.</param>
    /// <returns>The JSON response.</returns>
    private static string Respond(JsonElement request) => request.GetProperty("method").GetString() switch
    {
        "initialize" => """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-03-26","capabilities":{"tools":{}}}}""",
        "notifications/initialized" => string.Empty,
        "tools/list" => request.TryGetProperty("params", out _)
            ? """{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"second","inputSchema":{"type":"object"}}]}}"""
            : """{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"first","inputSchema":{"type":"object"}}],"nextCursor":"next"}}""",
        _ => """{"jsonrpc":"2.0","id":1,"result":{"content":[]}}""",
    };

    /// <summary>Posts one bounded test request.</summary>
    /// <param name="endpoint">The loopback endpoint.</param>
    /// <param name="json">The request body.</param>
    /// <returns>The response document.</returns>
    private static async Task<JsonDocument> PostAsync(string endpoint, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _client.PostAsync(new Uri(endpoint), content);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
