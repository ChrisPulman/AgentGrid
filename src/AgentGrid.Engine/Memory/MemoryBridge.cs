// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.Memory;

/// <summary>A turn-scoped, stateless MCP endpoint with a capability URL.</summary>
internal sealed class MemoryBridge : IAsyncDisposable
{
    /// <summary>Maximum request and result size.</summary>
    private const int BodyLimit = 65_536;

    /// <summary>Maximum HTTP header size.</summary>
    private const int HeaderLimit = 8_192;

    /// <summary>Maximum JSON nesting.</summary>
    private const int DepthLimit = 16;

    /// <summary>Invalid argument JSON-RPC error.</summary>
    private const int InvalidArguments = -32_602;

    /// <summary>Unknown JSON-RPC method.</summary>
    private const int UnknownMethod = -32_601;

    /// <summary>The read capability.</summary>
    private const string Recall = "agentgrid_recall";

    /// <summary>The write capability.</summary>
    private const string Remember = "agentgrid_remember";

    /// <summary>JSON-RPC result field.</summary>
    private const string Result = "result";

    /// <summary>Number of components in an HTTP request line.</summary>
    private const int RequestLineParts = 3;

    /// <summary>Socket backlog.</summary>
    private const int Backlog = 8;

    /// <summary>Capability entropy in bytes.</summary>
    private const int EntropyBytes = 32;

    /// <summary>Maximum request duration in seconds.</summary>
    private const int RequestSeconds = 30;

    /// <summary>Socket accepting local requests.</summary>
    private readonly TcpListener _listener;

    /// <summary>Bridge lifetime.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Scoped memory dispatcher.</summary>
    private readonly Func<string, string, CancellationToken, Task<string>> _invoke;

    /// <summary>Whether write access was granted.</summary>
    private readonly bool _canWrite;

    /// <summary>Secret capability path.</summary>
    private readonly string _path;

    /// <summary>Expected host authority.</summary>
    private readonly string _host;

    /// <summary>The serial connection processor.</summary>
    private readonly Task _loop;

    /// <summary>Optional general MCP dispatcher.</summary>
    private Func<JsonElement, CancellationToken, Task<string>>? _dispatch;

    /// <summary>Initializes a new instance of the <see cref="MemoryBridge"/> class.</summary>
    /// <param name="canWrite">Whether writes are granted.</param>
    /// <param name="invoke">The memory dispatcher.</param>
    private MemoryBridge(bool canWrite, Func<string, string, CancellationToken, Task<string>> invoke)
    {
        _canWrite = canWrite;
        _invoke = invoke;
        _listener = new(IPAddress.Loopback, 0);
        _listener.Start(Backlog);
        _host = $"127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)}";
        _path = $"/{Convert.ToHexString(RandomNumberGenerator.GetBytes(EntropyBytes))}";
        Endpoint = $"http://{_host}{_path}";
        _loop = RunAsync();
    }

    /// <summary>Gets the endpoint, which must be treated as a secret.</summary>
    internal string Endpoint { get; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        await _loop;
        _stop.Dispose();
    }

    /// <summary>Starts a bridge for a single provider invocation.</summary>
    /// <param name="canWrite">Whether to grant write access.</param>
    /// <param name="invoke">Scoped memory dispatcher.</param>
    /// <returns>The running bridge.</returns>
    internal static MemoryBridge Start(bool canWrite, Func<string, string, CancellationToken, Task<string>> invoke)
    {
        ArgumentNullException.ThrowIfNull(invoke);
        return new(canWrite, invoke);
    }

    /// <summary>Starts a bounded capability endpoint for a general MCP dispatcher.</summary>
    /// <param name="dispatch">The request dispatcher.</param>
    /// <returns>The running endpoint.</returns>
    internal static MemoryBridge Start(Func<JsonElement, CancellationToken, Task<string>> dispatch)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return new(false, static (_, _, _) => Task.FromResult(string.Empty)) { _dispatch = dispatch };
    }

    /// <summary>Reads a bounded HTTP header block.</summary>
    /// <param name="stream">The local connection.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The header lines.</returns>
    /// <exception cref="FormatException">The header block exceeds the size limit.</exception>
    private static async Task<string[]> ReadHeaderAsync(NetworkStream stream, CancellationToken token)
    {
        var header = new List<byte>();
        var one = new byte[1];
        while (header.Count < HeaderLimit)
        {
            await stream.ReadExactlyAsync(one, token);
            header.Add(one[0]);
            if (CollectionsMarshal.AsSpan(header).EndsWith("\r\n\r\n"u8))
            {
                return Encoding.ASCII.GetString(CollectionsMarshal.AsSpan(header)).Split("\r\n");
            }
        }

        throw new FormatException("HTTP headers exceed the size limit.");
    }

    /// <summary>Parses HTTP headers and rejects duplicates.</summary>
    /// <param name="lines">The complete HTTP header block.</param>
    /// <returns>The header map.</returns>
    /// <exception cref="FormatException">A header is malformed or duplicated.</exception>
    private static Dictionary<string, string> ParseHeaders(string[] lines)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length == 0)
            {
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim()))
            {
                throw new FormatException("Invalid HTTP headers.");
            }
        }

        return headers;
    }

    /// <summary>Checks body framing and media type.</summary>
    /// <param name="headers">The HTTP headers.</param>
    /// <param name="length">The bounded body length.</param>
    /// <returns>The validation status.</returns>
    private static HttpStatusCode ValidateBody(Dictionary<string, string> headers, out int length)
    {
        length = 0;
        if (headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out var text)
            || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out length) || length <= 0 || length > BodyLimit)
        {
            return HttpStatusCode.RequestEntityTooLarge;
        }

        return !headers.TryGetValue("Content-Type", out var contentType)
            || !contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase)
            ? HttpStatusCode.UnsupportedMediaType
            : HttpStatusCode.OK;
    }

    /// <summary>Reads one string argument.</summary>
    /// <param name="parameters">Tool parameters.</param>
    /// <param name="argument">The allowed argument name.</param>
    /// <param name="value">The argument text.</param>
    /// <returns>Whether the arguments are valid.</returns>
    private static bool TryReadArgument(JsonElement parameters, string argument, out string value)
    {
        value = string.Empty;
        if (!parameters.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(argument, out var element) || element.ValueKind != JsonValueKind.String || !HasSingleArgument(arguments))
        {
            return false;
        }

        value = element.GetString()!;
        return !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>Checks that an argument object contains one property.</summary>
    /// <param name="arguments">The argument object.</param>
    /// <returns>Whether there is exactly one property.</returns>
    private static bool HasSingleArgument(JsonElement arguments)
    {
        var properties = arguments.EnumerateObject();
        return properties.MoveNext() && !properties.MoveNext();
    }

    /// <summary>Writes a string argument tool schema.</summary>
    /// <param name="writer">The response writer.</param>
    /// <param name="name">The tool name.</param>
    /// <param name="argument">The argument name.</param>
    private static void WriteTool(Utf8JsonWriter writer, string name, string argument)
    {
        writer.WriteStartObject();
        writer.WriteString("name", name);
        writer.WritePropertyName("inputSchema");
        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WriteStartObject("properties");
        writer.WriteStartObject(argument);
        writer.WriteString("type", "string");
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartArray("required");
        writer.WriteStringValue(argument);
        writer.WriteEndArray();
        writer.WriteBoolean("additionalProperties", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Writes a JSON-RPC error.</summary>
    /// <param name="writer">The response writer.</param>
    /// <param name="code">The error code.</param>
    /// <param name="message">The safe error message.</param>
    private static void Error(Utf8JsonWriter writer, int code, string message)
    {
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    }

    /// <summary>Writes a closing HTTP response.</summary>
    /// <param name="stream">The local connection.</param>
    /// <param name="status">The HTTP status.</param>
    /// <param name="body">The response body.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The response writing.</returns>
    private static async Task ReplyAsync(NetworkStream stream, HttpStatusCode status, byte[]? body, CancellationToken token)
    {
        body ??= [];
        var statusText = ((int)status).ToString(CultureInfo.InvariantCulture);
        var length = body.Length.ToString(CultureInfo.InvariantCulture);
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {statusText} Response\r\nContent-Type: application/json\r\n"
            + $"Connection: close\r\nCache-Control: no-store\r\nContent-Length: {length}\r\n\r\n");
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(body, token);
    }

    /// <summary>Accepts bounded local requests until disposed.</summary>
    /// <returns>The server lifetime.</returns>
    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(RequestSeconds));
                await HandleAsync(client.GetStream(), timeout.Token);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or JsonException or InvalidOperationException or FormatException)
            {
                // Connections and malformed requests end without exposing request data.
            }
        }
    }

    /// <summary>Reads and validates a bounded HTTP request.</summary>
    /// <param name="stream">The local connection.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The request handling.</returns>
    private async Task HandleAsync(NetworkStream stream, CancellationToken token)
    {
        var lines = await ReadHeaderAsync(stream, token);
        var headers = ParseHeaders(lines);
        var status = ValidateRequest(lines[0].Split(' '), headers);
        if (status != HttpStatusCode.OK)
        {
            // Drain a bounded POST before closing so the TCP stack does not reset the rejection response.
            if (ValidateBody(headers, out var rejectedLength) == HttpStatusCode.OK && !headers.ContainsKey("Expect"))
            {
                await stream.ReadExactlyAsync(new byte[rejectedLength], token);
            }

            await ReplyAsync(stream, status, null, token);
            return;
        }

        status = ValidateBody(headers, out var length);
        if (status != HttpStatusCode.OK)
        {
            await ReplyAsync(stream, status, null, token);
            return;
        }

        await HandleJsonAsync(stream, length, token);
    }

    /// <summary>Checks the capability path and HTTP authority.</summary>
    /// <param name="request">The request line.</param>
    /// <param name="headers">The HTTP headers.</param>
    /// <returns>The validation status.</returns>
    private HttpStatusCode ValidateRequest(string[] request, Dictionary<string, string> headers)
    {
        if (request.Length != RequestLineParts || request[1] != _path || !headers.TryGetValue("Host", out var host)
            || host != _host || headers.ContainsKey("Origin"))
        {
            return HttpStatusCode.Forbidden;
        }

        return request[0] == "POST" ? HttpStatusCode.OK : HttpStatusCode.MethodNotAllowed;
    }

    /// <summary>Processes the bounded JSON-RPC body.</summary>
    /// <param name="stream">The local connection.</param>
    /// <param name="length">The body length.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The request handling.</returns>
    private async Task HandleJsonAsync(NetworkStream stream, int length, CancellationToken token)
    {
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, token);
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = DepthLimit });
        var root = document.RootElement;
        if (_dispatch is not null)
        {
            await HandleDispatchAsync(stream, root, token);
            return;
        }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("jsonrpc", out var version) || version.GetString() != "2.0"
            || !root.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String)
        {
            await ReplyAsync(stream, HttpStatusCode.BadRequest, null, token);
            return;
        }

        if (!root.TryGetProperty("id", out var id))
        {
            await ReplyAsync(stream, HttpStatusCode.Accepted, null, token);
            return;
        }

        if (id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
        {
            await ReplyAsync(stream, HttpStatusCode.BadRequest, null, token);
            return;
        }

        await using var output = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            await WriteResultAsync(root, method.GetString(), writer, token);
            writer.WriteEndObject();
        }

        await ReplyAsync(stream, HttpStatusCode.OK, output.ToArray(), token);
    }

    /// <summary>Forwards one general bounded MCP request.</summary>
    /// <param name="stream">The local connection.</param>
    /// <param name="root">The parsed request.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The response writing.</returns>
    private async Task HandleDispatchAsync(NetworkStream stream, JsonElement root, CancellationToken token)
    {
        var response = await _dispatch!(root, token);
        var bytes = Encoding.UTF8.GetBytes(response);
        var status = bytes.Length == 0 ? HttpStatusCode.Accepted : HttpStatusCode.OK;
        if (bytes.Length > BodyLimit)
        {
            await ReplyAsync(stream, HttpStatusCode.BadGateway, null, token);
            return;
        }

        await ReplyAsync(stream, status, bytes, token);
    }

    /// <summary>Writes the result for supported MCP methods.</summary>
    /// <param name="root">The request.</param>
    /// <param name="method">The method.</param>
    /// <param name="writer">The response writer.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The response writing.</returns>
    private async Task WriteResultAsync(JsonElement root, string? method, Utf8JsonWriter writer, CancellationToken token)
    {
        switch (method)
        {
            case "initialize":
            {
                writer.WritePropertyName(Result);
                writer.WriteRawValue("""{"protocolVersion":"2025-03-26","capabilities":{"tools":{}},"serverInfo":{"name":"agentgrid-memory","version":"1.0"}}""");
                break;
            }

            case "ping":
            {
                writer.WritePropertyName(Result);
                writer.WriteRawValue("{}");
                break;
            }

            case "tools/list":
            {
                WriteTools(writer);
                break;
            }

            case "tools/call":
            {
                await CallAsync(root, writer, token);
                break;
            }

            default:
            {
                Error(writer, UnknownMethod, "Unknown method");
                break;
            }
        }
    }

    /// <summary>Lists precisely the granted capabilities.</summary>
    /// <param name="writer">The response writer.</param>
    private void WriteTools(Utf8JsonWriter writer)
    {
        writer.WritePropertyName(Result);
        writer.WriteStartObject();
        writer.WriteStartArray("tools");
        WriteTool(writer, Recall, "query");
        if (_canWrite)
        {
            WriteTool(writer, Remember, "text");
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Reads only a granted tool and its declared argument.</summary>
    /// <param name="root">The request.</param>
    /// <param name="tool">The tool name.</param>
    /// <param name="value">The argument text.</param>
    /// <returns>Whether the request is allowed.</returns>
    private bool TryReadTool(JsonElement root, out string tool, out string value)
    {
        tool = string.Empty;
        value = string.Empty;
        if (!root.TryGetProperty("params", out var parameters) || parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        tool = name.GetString()!;
        if (tool != Recall && (tool != Remember || !_canWrite))
        {
            return false;
        }

        return TryReadArgument(parameters, tool == Recall ? "query" : "text", out value);
    }

    /// <summary>Validates and invokes one granted memory capability.</summary>
    /// <param name="root">The request.</param>
    /// <param name="writer">The response writer.</param>
    /// <param name="token">The request lifetime.</param>
    /// <returns>The memory operation.</returns>
    private async Task CallAsync(JsonElement root, Utf8JsonWriter writer, CancellationToken token)
    {
        if (!TryReadTool(root, out var tool, out var value))
        {
            Error(writer, InvalidArguments, "Invalid tool arguments");
            return;
        }

        string result;
        var failed = false;
        try
        {
            result = await _invoke(tool == Recall ? "recall" : "remember", value, token).WaitAsync(token);
        }
        catch (Exception)
        {
            result = "Memory operation failed.";
            failed = true;
        }

        if (result.Length > BodyLimit)
        {
            result = "Memory result exceeds the size limit.";
            failed = true;
        }

        writer.WritePropertyName(Result);
        writer.WriteStartObject();
        writer.WriteStartArray("content");
        writer.WriteStartObject();
        writer.WriteString("type", "text");
        writer.WriteString("text", result);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteBoolean("isError", failed);
        writer.WriteEndObject();
    }
}
