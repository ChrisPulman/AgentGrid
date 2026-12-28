// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.
using System.Net;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Memory;

namespace AgentGrid.Tests;

/// <summary>Checks the scoped MCP memory capability.</summary>
internal sealed class MemoryBridgeTests
{
    /// <summary>JSON media type.</summary>
    private const string JsonMediaType = "application/json";

    /// <summary>Invalid tool arguments error code.</summary>
    private const int InvalidArguments = -32_602;

    /// <summary>Shared connection pool for loopback tests.</summary>
    private static readonly HttpClient _client = new();

    /// <summary>Read-only bridges advertise recall and refuse writes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadOnlyBridgeRejectsWrites()
    {
        var calls = 0;
        await using var bridge = MemoryBridge.Start(false, (_, _, _) =>
        {
            calls++;
            return Task.FromResult("ok");
        });
        var client = _client;
        using var list = await PostAsync(client, bridge.Endpoint, """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        await Assert.That(list.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength()).IsEqualTo(1);
        using var call = await PostAsync(client, bridge.Endpoint, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"agentgrid_remember","arguments":{"text":"value"}}}""");
        await Assert.That(call.RootElement.GetProperty("error").GetProperty("code").GetInt32()).IsEqualTo(InvalidArguments);
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Tool calls preserve text and dispatch only the declared operation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DispatchesRecallAndRemember()
    {
        var operations = new List<string>();
        await using var bridge = MemoryBridge.Start(true, (operation, value, _) =>
        {
            operations.Add($"{operation}:{value}");
            return Task.FromResult("found");
        });
        var client = _client;
        using var recall = await PostAsync(client, bridge.Endpoint, """{"jsonrpc":"2.0","id":"a","method":"tools/call","params":{"name":"agentgrid_recall","arguments":{"query":"hello"}}}""");
        using var remember = await PostAsync(client, bridge.Endpoint, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"agentgrid_remember","arguments":{"text":"world"}}}""");
        await Assert.That(string.Join(",", operations)).IsEqualTo("recall:hello,remember:world");
        await Assert.That(recall.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()).IsEqualTo("found");
    }

    /// <summary>Browser origins and guessed endpoint paths cannot invoke tools.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsBrowserOriginsAndWrongPaths()
    {
        await using var bridge = MemoryBridge.Start(false, static (_, _, _) => Task.FromResult("ok"));
        var client = _client;
        using var origin = new HttpRequestMessage(HttpMethod.Post, bridge.Endpoint);
        origin.Headers.Add("Origin", "https://example.com");
        origin.Content = new StringContent("{}", Encoding.UTF8, JsonMediaType);
        using var response = await client.SendAsync(origin);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        using var wrong = await client.PostAsync(new Uri(new Uri(bridge.Endpoint), "/unknown"), new StringContent("{}", Encoding.UTF8, JsonMediaType));
        await Assert.That(wrong.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
    }

    /// <summary>Posts one MCP request.</summary>
    /// <param name="client">The HTTP client.</param>
    /// <param name="endpoint">The capability endpoint.</param>
    /// <param name="json">The request body.</param>
    /// <returns>The response document.</returns>
    private static async Task<JsonDocument> PostAsync(HttpClient client, string endpoint, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, JsonMediaType);
        using var response = await client.PostAsync(new Uri(endpoint), content);
        _ = response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
