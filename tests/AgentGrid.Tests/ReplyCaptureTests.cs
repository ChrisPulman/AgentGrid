// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Memory;
using AgentGrid.Engine.SharedTools;

namespace AgentGrid.Tests;

/// <summary>Checks bounded optional application capture on shared tool routes.</summary>
internal sealed class ReplyCaptureTests
{
    /// <summary>The protocol method property.</summary>
    private const string MethodProperty = "method";

    /// <summary>The resource read method.</summary>
    private const string ResourceRead = "resources/read";

    /// <summary>The tool discovery method.</summary>
    private const string ToolsList = "tools/list";

    /// <summary>The application resource declaration.</summary>
    private const string ResourceUri = "ui://view";

    /// <summary>The expected structured count.</summary>
    private const int StructuredCount = 3;

    /// <summary>The number of attempted captures.</summary>
    private const int CaptureAttempts = 6;

    /// <summary>The number of independent server routes.</summary>
    private const int ServerCount = 2;

    /// <summary>The number of permitted captures.</summary>
    private const int CaptureLimit = 4;

    /// <summary>The document size that exceeds the budget when captured twice.</summary>
    private const int LargeDocumentLength = 35_000;

    /// <summary>A granted invocation.</summary>
    private const string Call = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"view","arguments":{}}}""";

    /// <summary>A tool discovery request.</summary>
    private const string List = """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""";

    /// <summary>A plain successful result.</summary>
    private const string Plain = """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"Accessible result"}],"structuredContent":{"count":3}}}""";

    /// <summary>A successful embedded HTML result.</summary>
    private const string Embedded = """{"jsonrpc":"2.0","id":1,"result":{"content":[{"type":"text","text":"Accessible result"},"""
        + """{"type":"resource","resource":{"uri":"ui://view","mimeType":"text/html","text":"<p>Preview</p>"}}],"structuredContent":{"count":3}}}""";

    /// <summary>An application resource response.</summary>
    private const string Resource = """{"jsonrpc":"2.0","id":3,"result":{"contents":[{"uri":"ui://view","mimeType":"text/html;profile=mcp-app","text":"<p>Preview</p>"}]}}""";

    /// <summary>The shared connection pool for local protocol requests.</summary>
    private static HttpClient _client = null!;

    /// <summary>Creates the loopback client.</summary>
    [Before(HookType.Class)]
    public static void SetupHttp() => _client = new(new SocketsHttpHandler { UseProxy = false });

    /// <summary>Releases the shared HTTP client.</summary>
    [After(HookType.Class)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReleaseClient() => _client.Dispose();

    /// <summary>Embedded HTML is captured separately while the provider receives its original response.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task CapturesEmbeddedHtml()
    {
        RunReply? reply = null;
        await using var upstream = MemoryBridge.Start(static (_, _) => Task.FromResult(Embedded));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, value => reply = value);
        using var response = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(response.RootElement.GetRawText()).IsEqualTo(Embedded);
        await Assert.That(reply?.Html).IsEqualTo("<p>Preview</p>");
        await Assert.That(reply?.Fallback).IsEqualTo("Accessible result");
        using var result = JsonDocument.Parse(reply!.Result);
        await Assert.That(result.RootElement.GetProperty("content").GetArrayLength()).IsEqualTo(1);
        await Assert.That(result.RootElement.GetProperty("structuredContent").GetProperty("count").GetInt32()).IsEqualTo(StructuredCount);
    }

    /// <summary>Both metadata conventions fetch the resource from the original endpoint after a granted call.</summary>
    /// <param name="legacy">Whether the legacy metadata convention is used.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task CapturesDeclaredResource(bool legacy)
    {
        var reads = 0;
        RunReply? reply = null;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            var method = request.GetProperty(MethodProperty).GetString();
            if (method == ResourceRead)
            {
                reads++;
            }

            return Task.FromResult(method switch
            {
                ToolsList => Listing(legacy, ResourceUri),
                ResourceRead => Resource,
                _ => Plain,
            });
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, value => reply = value);
        using var listing = await PostAsync(proxy.Endpoint, List);
        await Assert.That(reads).IsEqualTo(0);
        using var response = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(response.RootElement.GetRawText()).IsEqualTo(Plain);
        await Assert.That(reads).IsEqualTo(1);
        await Assert.That(reply?.Html).IsEqualTo("<p>Preview</p>");
    }

    /// <summary>External resource addresses never trigger any fetch.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsExternalResourceAddress()
    {
        var reads = 0;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            var method = request.GetProperty(MethodProperty).GetString();
            reads += method == ResourceRead ? 1 : 0;
            return Task.FromResult(method == ToolsList ? Listing(false, "https://example.com/secret") : Plain);
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, static _ => { });
        using var listing = await PostAsync(proxy.Endpoint, List);
        using var response = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(reads).IsEqualTo(0);
    }

    /// <summary>Failed optional resource fetches preserve successful provider results.</summary>
    /// <param name="unsafeCredential">Whether the resource reflects a protected credential.</param>
    /// <returns>The test lifetime.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task PreservesResultOnResourceFailure(bool unsafeCredential)
    {
        var captured = false;
        await using var upstream = MemoryBridge.Start((request, _) => Task.FromResult(request.GetProperty(MethodProperty).GetString() switch
        {
            ToolsList => Listing(false, ResourceUri),
            ResourceRead => unsafeCredential ? Resource.Replace("Preview", "protected-secret", StringComparison.Ordinal) : "{}",
            _ => Plain,
        }));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, "protected-secret", ["view"], static () => true, _ => captured = true);
        using var listing = await PostAsync(proxy.Endpoint, List);
        using var response = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(response.RootElement.GetRawText()).IsEqualTo(Plain);
        await Assert.That(captured).IsFalse();
    }

    /// <summary>Only four capture attempts are available across endpoints in one turn.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task BoundsCaptureCountAcrossServers()
    {
        var count = 0;
        var budget = new SharedEndpoint.ReplyBudget();
        await using var upstream = MemoryBridge.Start(static (_, _) => Task.FromResult(Embedded));
        await using var first = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, _ => count++, budget);
        await using var second = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, _ => count++, budget);
        for (var index = 0; index < CaptureAttempts; index++)
        {
            using var response = await PostAsync(index % ServerCount == 0 ? first.Endpoint : second.Endpoint, Call);
        }

        await Assert.That(count).IsEqualTo(CaptureLimit);
    }

    /// <summary>Captured payload bytes share a single turn bound.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task BoundsTotalCaptureBytes()
    {
        var count = 0;
        var large = Embedded.Replace("Preview", new('x', LargeDocumentLength), StringComparison.Ordinal);
        await using var upstream = MemoryBridge.Start((_, _) => Task.FromResult(large));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, _ => count++);
        using var first = await PostAsync(proxy.Endpoint, Call);
        using var second = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(second.RootElement.GetRawText()).IsEqualTo(large);
    }

    /// <summary>Ungrantable invocations cannot initiate any resource reads.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RejectsUngrantableInvocation()
    {
        var calls = 0;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            calls++;
            return Task.FromResult(request.GetProperty(MethodProperty).GetString() == ToolsList ? Listing(false, ResourceUri) : Resource);
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, static _ => { });
        using var listing = await PostAsync(proxy.Endpoint, List);
        using var response = await PostAsync(proxy.Endpoint, Call.Replace("view", "denied", StringComparison.Ordinal));
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(response.RootElement.TryGetProperty("error", out _)).IsTrue();
    }

    /// <summary>Revocation during a resource read suppresses capture and delivery.</summary>
    /// <returns>The test lifetime.</returns>
    [Test]
    internal async Task RechecksResourceReadGrant()
    {
        var active = true;
        var captured = false;
        await using var upstream = MemoryBridge.Start((request, _) =>
        {
            var method = request.GetProperty(MethodProperty).GetString();
            if (method == ResourceRead)
            {
                active = false;
            }

            return Task.FromResult(method switch
            {
                ToolsList => Listing(false, ResourceUri),
                ResourceRead => Resource,
                _ => Plain,
            });
        });
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], () => active, _ => captured = true);
        using var listing = await PostAsync(proxy.Endpoint, List);
        using var response = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(captured).IsFalse();
        await Assert.That(response.RootElement.TryGetProperty("error", out _)).IsTrue();
    }

    /// <summary>Ordinary text calls do not consume the four app slots.</summary>
    /// <returns>The capture assertions.</returns>
    [Test]
    internal async Task TextCallsPreserveReplyCapacity()
    {
        const int plainCalls = 6;
        var response = Plain;
        var captured = false;
        await using var upstream = MemoryBridge.Start((_, _) => Task.FromResult(response));
        await using var proxy = SharedEndpoint.Start(upstream.Endpoint, string.Empty, ["view"], static () => true, _ => captured = true);
        for (var index = 0; index < plainCalls; index++)
        {
            using var text = await PostAsync(proxy.Endpoint, Call);
        }

        await Assert.That(captured).IsFalse();
        response = Embedded;
        using var app = await PostAsync(proxy.Endpoint, Call);
        await Assert.That(captured).IsTrue();
    }

    /// <summary>Builds a schema listing without serializer reflection.</summary>
    /// <param name="legacy">Whether to use legacy metadata.</param>
    /// <param name="uri">The declared resource address.</param>
    /// <returns>The tool listing.</returns>
    private static string Listing(bool legacy, string uri)
    {
        var metadata = legacy ? $"\"ui/resourceUri\":\"{uri}\"" : $"\"ui\":{{\"resourceUri\":\"{uri}\"}}";
        return $$$"""{"jsonrpc":"2.0","id":2,"result":{"tools":[{"name":"view","_meta":{ {{{metadata}}} },"inputSchema":{"type":"object"}}]}}""";
    }

    /// <summary>Posts a provider protocol request.</summary>
    /// <param name="endpoint">The local capability endpoint.</param>
    /// <param name="json">The protocol request.</param>
    /// <returns>The response document.</returns>
    private static async Task<JsonDocument> PostAsync(string endpoint, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _client.PostAsync(new Uri(endpoint), content);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
