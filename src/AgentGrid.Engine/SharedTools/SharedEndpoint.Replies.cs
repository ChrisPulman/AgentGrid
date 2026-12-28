// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Captures optional MCP application replies without changing tool responses.</summary>
internal static partial class SharedEndpoint
{
    /// <summary>The JSON content array name.</summary>
    private const string ReplyContent = "content";

    /// <summary>Inspects successful granted protocol exchanges for optional application content.</summary>
    /// <param name="endpoint">The original endpoint.</param>
    /// <param name="credential">The protected credential.</param>
    /// <param name="active">The live grant predicate.</param>
    /// <param name="request">The provider request.</param>
    /// <param name="response">The unchanged response.</param>
    /// <param name="capture">The capture state.</param>
    /// <param name="token">The turn lifetime.</param>
    /// <returns>The capture operation.</returns>
    private static async Task CaptureAsync(Uri endpoint, string credential, Func<bool> active, JsonElement request, string response, ReplyCapture capture, CancellationToken token)
    {
        try
        {
            if (capture.Receive is null || !active())
            {
                return;
            }

            using var document = Parse(response);
            var result = ReadResult(document.RootElement);
            if (request.GetProperty("method").GetString() == "tools/list")
            {
                RememberResources(result, capture);
                return;
            }

            if (request.GetProperty("method").GetString() != "tools/call")
            {
                return;
            }

            await CaptureResultAsync(endpoint, credential, active, request, result, capture, token);
        }
        catch (Exception ex)
        {
            Trace.TraceInformation("Optional shared reply capture failed ({0}).", ex.GetType().Name);
        }
    }

    /// <summary>Captures one successful granted tool result.</summary>
    /// <param name="endpoint">The original endpoint.</param>
    /// <param name="credential">The protected credential.</param>
    /// <param name="active">The live grant predicate.</param>
    /// <param name="request">The granted request.</param>
    /// <param name="result">The successful tool result.</param>
    /// <param name="capture">The capture state.</param>
    /// <param name="token">The turn lifetime.</param>
    /// <returns>The capture operation.</returns>
    private static async Task CaptureResultAsync(
        Uri endpoint,
        string credential,
        Func<bool> active,
        JsonElement request,
        JsonElement result,
        ReplyCapture capture,
        CancellationToken token)
    {
        var html = EmbeddedHtml(result);
        var name = request.GetProperty("params").GetProperty("name").GetString()!;
        var uri = capture.Resources.GetValueOrDefault(name);
        if (html is null && uri is null)
        {
            return;
        }

        if (!capture.Budget.Reserve())
        {
            return;
        }

        if (html is null && active())
        {
            var read = $$$"""{"jsonrpc":"2.0","id":3,"method":"resources/read","params":{"uri":"{{{JavaScriptEncoder.Default.Encode(uri!)}}}"}}""";
            using var resource = Parse(await SendAsync(endpoint, credential, read, token));
            html = ReadHtml(ReadResult(resource.RootElement), "contents");
        }

        if (!string.IsNullOrWhiteSpace(html) && active())
        {
            PublishReply(capture, result, html, active);
        }
    }

    /// <summary>Delivers an authorized reply within the shared turn budget.</summary>
    /// <param name="capture">Bounded receiver.</param>
    /// <param name="result">Tool result.</param>
    /// <param name="html">Resource text.</param>
    /// <param name="active">Current grant predicate.</param>
    private static void PublishReply(ReplyCapture capture, JsonElement result, string html, Func<bool> active)
    {
        var clean = CleanResult(result);
        var fallback = PlainFallback(result);
        var size = Encoding.UTF8.GetByteCount(html) + Encoding.UTF8.GetByteCount(clean) + Encoding.UTF8.GetByteCount(fallback);
        if (capture.Budget.Accept(size) && active())
        {
            capture.Receive?.Invoke(new(html, fallback, clean, string.Empty));
        }
    }

    /// <summary>Records only granted tool application resource declarations.</summary>
    /// <param name="result">The tool listing.</param>
    /// <param name="capture">The capture state.</param>
    private static void RememberResources(JsonElement result, ReplyCapture capture)
    {
        foreach (var tool in result.GetProperty("tools").EnumerateArray())
        {
            var name = tool.GetProperty("name").GetString()!;
            if (!capture.Allowed.Contains(name) || !tool.TryGetProperty("_meta", out var meta) || meta.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var value = ResourceDeclaration(meta);
            if (value.ValueKind == JsonValueKind.String && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri) && uri.Scheme == "ui")
            {
                capture.Resources[name] = value.GetString()!;
            }
        }
    }

    /// <summary>Reads either supported application metadata convention.</summary>
    /// <param name="meta">The tool metadata object.</param>
    /// <returns>The optional resource declaration.</returns>
    private static JsonElement ResourceDeclaration(JsonElement meta)
    {
        JsonElement value = default;
        if (meta.TryGetProperty("ui", out var ui) && ui.ValueKind == JsonValueKind.Object)
        {
            _ = ui.TryGetProperty("resourceUri", out value);
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            _ = meta.TryGetProperty("ui/resourceUri", out value);
        }

        return value;
    }

    /// <summary>Reads an embedded application resource.</summary>
    /// <param name="result">The tool result.</param>
    /// <returns>The optional HTML document.</returns>
    private static string? EmbeddedHtml(JsonElement result)
    {
        if (result.TryGetProperty(ReplyContent, out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("resource", out var resource) && IsHtml(resource))
                {
                    return resource.GetProperty("text").GetString();
                }
            }
        }

        return null;
    }

    /// <summary>Reads an HTML application document from a resource response.</summary>
    /// <param name="result">The resource result.</param>
    /// <param name="property">The resource array name.</param>
    /// <returns>The optional document.</returns>
    private static string? ReadHtml(JsonElement result, string property)
    {
        if (result.TryGetProperty(property, out var contents) && contents.ValueKind == JsonValueKind.Array)
        {
            foreach (var resource in contents.EnumerateArray())
            {
                if (IsHtml(resource, true))
                {
                    return resource.GetProperty("text").GetString();
                }
            }
        }

        return null;
    }

    /// <summary>Recognizes textual HTML resources with the MCP application profile.</summary>
    /// <param name="resource">The resource value.</param>
    /// <param name="requireProfile">Whether an application profile is required.</param>
    /// <returns>Whether the resource contains HTML text.</returns>
    private static bool IsHtml(JsonElement resource, bool requireProfile = false) => resource.ValueKind == JsonValueKind.Object
        && resource.TryGetProperty("mimeType", out var mime) && mime.ValueKind == JsonValueKind.String
        && mime.GetString()!.Split(';')[0].Trim().Equals("text/html", StringComparison.OrdinalIgnoreCase)
        && (!requireProfile || HasAppProfile(mime.GetString()!))
        && resource.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String;

    /// <summary>Checks the declared application media profile.</summary>
    /// <param name="mime">The media type declaration.</param>
    /// <returns>Whether the application profile is present.</returns>
    private static bool HasAppProfile(string mime)
    {
        var parts = mime.Split(';');
        for (var index = 1; index < parts.Length; index++)
        {
            if (parts[index].Trim().Equals("profile=mcp-app", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes embedded HTML from the result sent to the application.</summary>
    /// <param name="result">The original result object.</param>
    /// <returns>The result JSON.</returns>
    private static string CleanResult(JsonElement result)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var property in result.EnumerateObject())
            {
                if (property.Name != ReplyContent || property.Value.ValueKind != JsonValueKind.Array)
                {
                    property.WriteTo(writer);
                    continue;
                }

                writer.WriteStartArray(ReplyContent);
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("resource", out var resource) || !IsHtml(resource))
                    {
                        item.WriteTo(writer);
                    }
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Extracts accessible text from the tool result.</summary>
    /// <param name="result">The tool result.</param>
    /// <returns>Plain text suitable for the transcript.</returns>
    private static string PlainFallback(JsonElement result)
    {
        var fallback = new StringBuilder();
        if (result.TryGetProperty(ReplyContent, out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("type", out var type) && type.GetString() == "text"
                    && item.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
                {
                    _ = fallback.AppendLine(value.GetString());
                }
            }
        }

        return fallback.ToString().Trim();
    }

    /// <summary>Shares count and byte bounds across a provider turn.</summary>
    internal sealed class ReplyBudget
    {
        /// <summary>Maximum capture attempts per turn.</summary>
        private const int CaptureLimit = 4;

        /// <summary>Synchronizes budget updates.</summary>
        private readonly Lock _gate = new();

        /// <summary>Number of inspected calls.</summary>
        private int _calls;

        /// <summary>Number of accepted payload bytes.</summary>
        private int _bytes;

        /// <summary>Reserves one bounded capture attempt.</summary>
        /// <returns>Whether another attempt is permitted.</returns>
        internal bool Reserve()
        {
            lock (_gate)
            {
                var allowed = _calls < CaptureLimit;
                _calls++;
                return allowed;
            }
        }

        /// <summary>Reserves payload bytes.</summary>
        /// <param name="bytes">The payload size.</param>
        /// <returns>Whether the payload fits.</returns>
        internal bool Accept(int bytes)
        {
            lock (_gate)
            {
                if (bytes > BodyLimit - _bytes)
                {
                    return false;
                }

                _bytes += bytes;
                return true;
            }
        }
    }

    /// <summary>Keeps application declarations local to their endpoint.</summary>
    /// <param name="receive">The optional receiver.</param>
    /// <param name="budget">The shared turn budget.</param>
    /// <param name="allowed">The granted tool names.</param>
    private sealed class ReplyCapture(Action<RunReply>? receive, ReplyBudget budget, HashSet<string> allowed)
    {
        /// <summary>Gets the granted tool names.</summary>
        internal HashSet<string> Allowed { get; } = allowed;

        /// <summary>Gets the optional receiver.</summary>
        internal Action<RunReply>? Receive { get; } = receive;

        /// <summary>Gets the shared turn budget.</summary>
        internal ReplyBudget Budget { get; } = budget;

        /// <summary>Gets granted resource declarations for this endpoint.</summary>
        internal ConcurrentDictionary<string, string> Resources { get; } = new(StringComparer.Ordinal);
    }
}
