// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Memory;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Validates and scopes stateless shared MCP endpoints.</summary>
internal static partial class SharedEndpoint
{
    /// <summary>Maximum wire response size.</summary>
    private const int BodyLimit = 65_536;

    /// <summary>Maximum JSON depth.</summary>
    private const int DepthLimit = 16;

    /// <summary>Request timeout in seconds.</summary>
    private const int TimeoutSeconds = 30;

    /// <summary>Maximum discovery pages.</summary>
    private const int PageLimit = 64;

    /// <summary>JSON content type.</summary>
    private const string JsonType = "application/json";

    /// <summary>Initialization request.</summary>
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"""
        + "\"clientInfo\":{\"name\":\"agentgrid\",\"version\":\"1.0\"}}}";

    /// <summary>Initialized notification.</summary>
    private const string Initialized = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";

    /// <summary>Shared transport without redirects or ambient credentials.</summary>
    private static readonly HttpClient _client = CreateClient();

    /// <summary>Discovers all tools from a stateless JSON MCP endpoint.</summary>
    /// <param name="url">The endpoint address.</param>
    /// <param name="credential">The optional bearer credential.</param>
    /// <param name="token">The discovery lifetime.</param>
    /// <returns>The complete unique tool names.</returns>
    /// <exception cref="InvalidOperationException">The endpoint cannot be used safely.</exception>
    internal static async Task<string[]> ProbeAsync(string url, string credential, CancellationToken token)
    {
        var endpoint = Validate(url);
        using var initialized = Parse(await SendAsync(endpoint, credential, Initialize, token));
        ValidateInitialization(initialized.RootElement);
        _ = await SendAsync(endpoint, credential, Initialized, token);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        for (var page = 0; page < PageLimit; page++)
        {
            var request = CreateListRequest(cursor);
            using var document = Parse(await SendAsync(endpoint, credential, request, token));
            cursor = ReadTools(document.RootElement, names);
            if (cursor is null)
            {
                return names.Count > 0 ? [.. names] : throw new InvalidOperationException("The shared endpoint advertises no tools.");
            }

            if (!cursors.Add(cursor))
            {
                throw new InvalidOperationException("The shared endpoint repeats a discovery cursor.");
            }
        }

        throw new InvalidOperationException("Shared tool discovery exceeds the page limit.");
    }

    /// <summary>Starts a capability proxy restricted to one run and tool grant.</summary>
    /// <param name="url">The endpoint address.</param>
    /// <param name="credential">The optional bearer credential.</param>
    /// <param name="tools">The granted tool names.</param>
    /// <param name="active">Whether the grant remains active.</param>
    /// <param name="reply">Optional interactive reply receiver.</param>
    /// <param name="budget">Shared turn capture budget.</param>
    /// <returns>The loopback capability endpoint.</returns>
    /// <exception cref="InvalidOperationException">The endpoint or tool grant is invalid.</exception>
    internal static MemoryBridge Start(string url, string credential, string[] tools, Func<bool> active, Action<RunReply>? reply = null, ReplyBudget? budget = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(active);
        var endpoint = Validate(url);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tool in tools)
        {
            if (string.IsNullOrWhiteSpace(tool) || !allowed.Add(tool))
            {
                throw new InvalidOperationException("The shared tool grant is invalid.");
            }
        }

        if (allowed.Count == 0)
        {
            throw new InvalidOperationException("The shared tool grant is empty.");
        }

        var capture = new ReplyCapture(reply, budget ?? new ReplyBudget(), allowed);
        return MemoryBridge.Start((root, token) => DispatchAsync(endpoint, credential, allowed, active, root, capture, token));
    }

    /// <summary>Creates the shared stateless transport.</summary>
    /// <returns>The bounded HTTP client.</returns>
    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false };
        return new(handler) { Timeout = TimeSpan.FromSeconds(TimeoutSeconds) };
    }

    /// <summary>Validates an endpoint without exposing its address.</summary>
    /// <param name="url">The supplied address.</param>
    /// <returns>The validated endpoint.</returns>
    /// <exception cref="InvalidOperationException">The address violates endpoint policy.</exception>
    private static Uri Validate(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Invalid shared endpoint address.");
        }

        var loopback = IPAddress.TryParse(uri.Host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
        if (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !loopback))
        {
            throw new InvalidOperationException("Shared endpoints require HTTPS or literal loopback HTTP.");
        }

        return uri;
    }

    /// <summary>Parses bounded protocol JSON.</summary>
    /// <param name="json">The response text.</param>
    /// <returns>The parsed response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonDocument Parse(string json) => JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = DepthLimit });

    /// <summary>Checks that initialization negotiated the supported stateless protocol.</summary>
    /// <param name="root">The response envelope.</param>
    /// <exception cref="InvalidOperationException">The negotiated protocol is unsupported.</exception>
    private static void ValidateInitialization(JsonElement root)
    {
        var result = ReadResult(root);
        if (!result.TryGetProperty("protocolVersion", out var version) || version.GetString() != "2025-03-26")
        {
            throw new InvalidOperationException("The shared endpoint protocol is unsupported.");
        }
    }

    /// <summary>Reads a successful JSON-RPC result.</summary>
    /// <param name="root">The response envelope.</param>
    /// <returns>The result object.</returns>
    /// <exception cref="InvalidOperationException">The envelope is not successful.</exception>
    private static JsonElement ReadResult(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _)
            || !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("The shared endpoint returned an invalid response.");
        }

        return result;
    }

    /// <summary>Creates a paged discovery request.</summary>
    /// <param name="cursor">The continuation cursor.</param>
    /// <returns>The request JSON.</returns>
    private static string CreateListRequest(string? cursor) => cursor is null
        ? """{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""
        : $$$"""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"cursor":"{{{JavaScriptEncoder.Default.Encode(cursor)}}}"}}""";

    /// <summary>Collects one complete discovery page.</summary>
    /// <param name="root">The response envelope.</param>
    /// <param name="names">Previously discovered names.</param>
    /// <returns>The optional continuation cursor.</returns>
    /// <exception cref="InvalidOperationException">The tool listing is malformed or duplicated.</exception>
    private static string? ReadTools(JsonElement root, HashSet<string> names)
    {
        var result = ReadResult(root);
        if (!result.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Invalid shared tool listing.");
        }

        foreach (var tool in tools.EnumerateArray())
        {
            if (!AddToolName(tool, names))
            {
                throw new InvalidOperationException("Invalid or duplicate shared tool name.");
            }
        }

        if (!result.TryGetProperty("nextCursor", out var cursor))
        {
            return null;
        }

        return cursor.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(cursor.GetString())
            ? cursor.GetString()
            : throw new InvalidOperationException("Invalid shared tool cursor.");
    }

    /// <summary>Adds one well-formed unique tool name.</summary>
    /// <param name="tool">The tool schema.</param>
    /// <param name="names">The discovered names.</param>
    /// <returns>Whether the name is valid and unique.</returns>
    private static bool AddToolName(JsonElement tool, HashSet<string> names) =>
        tool.ValueKind == JsonValueKind.Object && tool.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(name.GetString()) && names.Add(name.GetString()!);
}
