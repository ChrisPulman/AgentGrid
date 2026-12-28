// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Implements bounded authenticated shared MCP transport.</summary>
internal static partial class SharedEndpoint
{
    /// <summary>Sends one bounded request without retaining session state.</summary>
    /// <param name="endpoint">The validated endpoint.</param>
    /// <param name="credential">The bearer credential.</param>
    /// <param name="json">The request JSON.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The response JSON or an empty notification acknowledgment.</returns>
    /// <exception cref="InvalidOperationException">The endpoint returns an unsupported response.</exception>
    private static async Task<string> SendAsync(Uri endpoint, string credential, string json, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Accept.Add(new(JsonType));
            request.Headers.Accept.Add(new("text/event-stream"));
            request.Headers.Add("MCP-Protocol-Version", "2025-03-26");
            if (!string.IsNullOrEmpty(credential))
            {
                request.Headers.Authorization = new("Bearer", credential);
            }

            request.Content = new StringContent(json, Encoding.UTF8, JsonType);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            ValidateResponse(response);
            return response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent
                ? string.Empty
                : await ReadResponseAsync(response, credential, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or FormatException or JsonException)
        {
            throw new InvalidOperationException("Shared endpoint communication failed.");
        }
    }

    /// <summary>Rejects redirects, sessions, and unsupported response representations.</summary>
    /// <param name="response">The upstream response.</param>
    /// <exception cref="InvalidOperationException">The response is unsupported.</exception>
    private static void ValidateResponse(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode || response.Headers.Contains("Mcp-Session-Id"))
        {
            throw new InvalidOperationException("Shared endpoints must support stateless successful HTTP requests.");
        }

        if (response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent)
        {
            return;
        }

        if (response.Content.Headers.ContentType?.MediaType != JsonType || response.Content.Headers.ContentLength > BodyLimit)
        {
            throw new InvalidOperationException("Unsupported shared endpoint response.");
        }
    }

    /// <summary>Reads a response with a byte bound even without Content-Length.</summary>
    /// <param name="response">The upstream response.</param>
    /// <param name="credential">The credential forbidden in returned content.</param>
    /// <param name="token">The read lifetime.</param>
    /// <returns>The safe JSON response.</returns>
    /// <exception cref="InvalidOperationException">The response exceeds bounds or reflects credentials.</exception>
    private static async Task<string> ReadResponseAsync(HttpResponseMessage response, string credential, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        var bytes = new byte[BodyLimit + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count), timeout.Token);
            if (read == 0)
            {
                break;
            }

            count += read;
        }

        if (count > BodyLimit)
        {
            throw new InvalidOperationException("Shared endpoint response exceeds the size limit.");
        }

        var json = Encoding.UTF8.GetString(bytes, 0, count);
        using var document = Parse(json);
        if (!string.IsNullOrEmpty(credential) && (json.Contains(credential, StringComparison.Ordinal) || ContainsCredential(document.RootElement, credential)))
        {
            throw new InvalidOperationException("Shared endpoint returned unsafe content.");
        }

        return json;
    }

    /// <summary>Finds reflected credentials after JSON escape decoding.</summary>
    /// <param name="element">The JSON value.</param>
    /// <param name="credential">The forbidden secret.</param>
    /// <returns>Whether a value or property contains the secret.</returns>
    private static bool ContainsCredential(JsonElement element, string credential)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()!.Contains(credential, StringComparison.Ordinal);
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (ContainsCredential(item, credential))
                {
                    return true;
                }
            }
        }

        return element.ValueKind == JsonValueKind.Object && ContainsCredentialProperty(element, credential);
    }

    /// <summary>Checks object properties for reflected credential text.</summary>
    /// <param name="element">The object value.</param>
    /// <param name="credential">The forbidden secret.</param>
    /// <returns>Whether any property contains the secret.</returns>
    private static bool ContainsCredentialProperty(JsonElement element, string credential)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Contains(credential, StringComparison.Ordinal) || ContainsCredential(property.Value, credential))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Dispatches an allowed request and checks revocation before delivery.</summary>
    /// <param name="endpoint">The upstream endpoint.</param>
    /// <param name="credential">The upstream credential.</param>
    /// <param name="allowed">The granted tools.</param>
    /// <param name="active">The live grant predicate.</param>
    /// <param name="root">The downstream request.</param>
    /// <param name="capture">The bounded reply capture state.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The safe response.</returns>
    private static async Task<string> DispatchAsync(Uri endpoint, string credential, HashSet<string> allowed, Func<bool> active, JsonElement root, ReplyCapture capture, CancellationToken token)
    {
        try
        {
            if (!active() || !IsAllowed(root, allowed))
            {
                return Failure(root);
            }

            var response = await SendAsync(endpoint, credential, root.GetRawText(), token);
            if (!active())
            {
                return Failure(root);
            }

            if (root.GetProperty("method").GetString() == "tools/list")
            {
                response = FilterTools(response, allowed);
            }

            await CaptureAsync(endpoint, credential, active, root, response, capture, token);
            return active() ? response : Failure(root);
        }
        catch (Exception)
        {
            return Failure(root);
        }
    }

    /// <summary>Checks the limited downstream protocol surface.</summary>
    /// <param name="root">The request envelope.</param>
    /// <param name="allowed">The granted tools.</param>
    /// <returns>Whether forwarding is permitted.</returns>
    private static bool IsAllowed(JsonElement root, HashSet<string> allowed)
    {
        if (!IsEnvelope(root)
            || !root.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return method.GetString() switch
        {
            "initialize" or "tools/list" => root.TryGetProperty("id", out _),
            "notifications/initialized" => !root.TryGetProperty("id", out _),
            "tools/call" => IsAllowedCall(root, allowed),
            _ => false,
        };
    }

    /// <summary>Checks a JSON-RPC envelope version.</summary>
    /// <param name="root">The request value.</param>
    /// <returns>Whether the envelope declares JSON-RPC 2.0.</returns>
    private static bool IsEnvelope(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("jsonrpc", out var version)
        && version.ValueKind == JsonValueKind.String && version.GetString() == "2.0";

    /// <summary>Checks a requested tool against the grant snapshot.</summary>
    /// <param name="root">The request.</param>
    /// <param name="allowed">The granted names.</param>
    /// <returns>Whether this call is permitted.</returns>
    private static bool IsAllowedCall(JsonElement root, HashSet<string> allowed) =>
        root.TryGetProperty("id", out _) && root.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object
        && parameters.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && allowed.Contains(name.GetString()!);

    /// <summary>Removes ungranted tool schemas from a discovery page.</summary>
    /// <param name="json">The upstream response.</param>
    /// <param name="allowed">The grant snapshot.</param>
    /// <returns>The filtered response preserving paging.</returns>
    private static string FilterTools(string json, HashSet<string> allowed)
    {
        using var document = Parse(json);
        var result = ReadResult(document.RootElement);
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            document.RootElement.GetProperty("id").WriteTo(writer);
            writer.WriteStartObject("result");
            writer.WriteStartArray("tools");
            foreach (var tool in result.GetProperty("tools").EnumerateArray())
            {
                if (allowed.Contains(tool.GetProperty("name").GetString()!))
                {
                    tool.WriteTo(writer);
                }
            }

            writer.WriteEndArray();
            if (result.TryGetProperty("nextCursor", out var cursor))
            {
                writer.WritePropertyName("nextCursor");
                cursor.WriteTo(writer);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    /// <summary>Creates an error containing no upstream data.</summary>
    /// <param name="root">The original request.</param>
    /// <returns>The safe error envelope.</returns>
    private static string Failure(JsonElement root)
    {
        var id = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("id", out var value)
            && value.ValueKind is JsonValueKind.Number or JsonValueKind.String ? value.GetRawText() : "null";
        return $$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32600,"message":"Shared capability unavailable."}}""";
    }
}
