// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Serves the bounded MCP stdio lifecycle using an explicitly authorized dispatcher.</summary>
internal static partial class McpProtocol
{
    /// <summary>Maximum characters in a single incoming message.</summary>
    private const int MaximumLine = 256 * 1024;

    /// <summary>Newest supported MCP version.</summary>
    private const string Version = "2025-11-25";

    /// <summary>JSON-RPC version.</summary>
    private const string RpcVersion = "2.0";

    /// <summary>JSON parse error.</summary>
    private const int ParseError = -32_700;

    /// <summary>Invalid JSON-RPC envelope.</summary>
    private const int InvalidRequest = -32_600;

    /// <summary>Unknown JSON-RPC method.</summary>
    private const int MethodMissing = -32_601;

    /// <summary>Invalid method parameters.</summary>
    private const int InvalidParams = -32_602;

    /// <summary>Runs one client until its input closes.</summary>
    /// <param name="input">UTF-8 decoded standard input.</param>
    /// <param name="output">Protocol-only standard output.</param>
    /// <param name="invoke">Rechecks client permission and executes an allowed tool.</param>
    /// <param name="token">Server shutdown.</param>
    /// <returns>Zero after normal end of input.</returns>
    internal static async Task<int> RunAsync(TextReader input, TextWriter output, Func<string, string, CancellationToken, Task<string>> invoke, CancellationToken token)
    {
        var session = new Session(invoke);
        var reader = new Lines(input);
        while (await reader.ReadAsync(token).ConfigureAwait(false) is { } line)
        {
            var response = line.Length > MaximumLine
                ? Error(default, InvalidRequest, "Message exceeds the input limit.")
                : await session.HandleAsync(line, token).ConfigureAwait(false);
            if (response is null)
            {
                continue;
            }

            await output.WriteLineAsync(response.AsMemory(), token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Maintains protocol negotiation independently for each subprocess.</summary>
    /// <param name="invoke">Permission-enforcing dispatcher.</param>
    private sealed class Session(Func<string, string, CancellationToken, Task<string>> invoke)
    {
        /// <summary>Whether initialization was negotiated.</summary>
        private bool _initialized;

        /// <summary>Whether the client acknowledged initialization.</summary>
        private bool _ready;

        /// <summary>Processes one complete frame.</summary>
        /// <param name="line">Single JSON value.</param>
        /// <param name="token">Shutdown.</param>
        /// <returns>The response, or null for notifications.</returns>
        internal async Task<string?> HandleAsync(string line, CancellationToken token)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var request = document.RootElement;
                if (!Envelope(request))
                {
                    return Error(default, InvalidRequest, "Invalid request.");
                }

                var method = request.GetProperty("method").GetString();
                var hasId = request.TryGetProperty("id", out var id);
                if (!hasId)
                {
                    _ready |= _initialized && method == "notifications/initialized";
                    return null;
                }

                var parameters = request.TryGetProperty("params", out var value) ? value : default;
                return await DispatchAsync(id, method, parameters, token).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Error(default, ParseError, "Invalid JSON.");
            }
        }

        /// <summary>Handles negotiated methods and lifecycle errors.</summary>
        /// <param name="id">Request identity.</param>
        /// <param name="method">Requested method.</param>
        /// <param name="parameters">Method inputs.</param>
        /// <param name="token">Shutdown.</param>
        /// <returns>The response.</returns>
        private Task<string> DispatchAsync(JsonElement id, string? method, JsonElement parameters, CancellationToken token)
        {
            if (method == "ping")
            {
                return Task.FromResult(Result(id, static writer =>
                {
                    writer.WriteStartObject();
                    writer.WriteEndObject();
                }));
            }

            if (method == "initialize")
            {
                return Task.FromResult(Initialize(id, parameters));
            }

            return !_ready ? Task.FromResult(Error(id, InvalidRequest, "Complete initialization first.")) : ExecuteAsync(id, method, parameters, token);
        }

        /// <summary>Negotiates a known protocol version once.</summary>
        /// <param name="id">Request identity.</param>
        /// <param name="parameters">Client version and capabilities.</param>
        /// <returns>The initialize response.</returns>
        private string Initialize(JsonElement id, JsonElement parameters)
        {
            if (_initialized || !Text(parameters, "protocolVersion", out var requested))
            {
                return Error(id, InvalidParams, "Supply one initialization request with a protocol version.");
            }

            var version = requested is "2024-11-05" or "2025-03-26" or "2025-06-18" or Version ? requested : Version;
            _initialized = true;
            return Result(id, writer => WriteInitialization(writer, version));
        }

        /// <summary>Executes only the advertised tools.</summary>
        /// <param name="id">Request identity.</param>
        /// <param name="method">Requested operation.</param>
        /// <param name="parameters">Method inputs.</param>
        /// <param name="token">Shutdown.</param>
        /// <returns>The bounded result or sanitized failure.</returns>
        private async Task<string> ExecuteAsync(JsonElement id, string? method, JsonElement parameters, CancellationToken token)
        {
            if (method is not ("tools/list" or "tools/call"))
            {
                return Error(id, MethodMissing, "Method not found.");
            }

            try
            {
                var allowed = await invoke("capabilities", "{}", token).ConfigureAwait(false);
                return method == "tools/list"
                    ? Result(id, writer => WriteTools(writer, allowed))
                    : await CallAsync(id, parameters, allowed, token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                return ToolResult(id, "The client is not authorized or the operation could not be confirmed.", true);
            }
        }

        /// <summary>Checks the tool name and exact input schema before dispatch.</summary>
        /// <param name="id">Request identity.</param>
        /// <param name="parameters">Tool call.</param>
        /// <param name="allowed">Current client capability names.</param>
        /// <param name="token">Shutdown.</param>
        /// <returns>The result.</returns>
        private async Task<string> CallAsync(JsonElement id, JsonElement parameters, string allowed, CancellationToken token)
        {
            const int maximumResult = 1024 * 1024;
            if (!Text(parameters, "name", out var name) || !parameters.TryGetProperty("arguments", out var arguments) || !Arguments(name, arguments))
            {
                return Error(id, InvalidParams, "Supply a supported tool and its exact arguments.");
            }

            if (!Allowed(allowed, name))
            {
                return ToolResult(id, "This client is not authorized for the tool.", true);
            }

            var answer = await invoke(name, arguments.GetRawText(), token).ConfigureAwait(false);
            return answer.Length > maximumResult ? ToolResult(id, "The result exceeds the output limit.", true) : ToolResult(id, answer, false);
        }
    }

    /// <summary>Reads bounded newline-delimited messages without allocating an unbounded line.</summary>
    /// <param name="input">Decoded input.</param>
    private sealed class Lines(TextReader input)
    {
        /// <summary>Read block size.</summary>
        private const int BlockSize = 4096;

        /// <summary>Buffered input.</summary>
        private readonly char[] _buffer = new char[BlockSize];

        /// <summary>Next unread character.</summary>
        private int _index;

        /// <summary>Number of valid buffered characters.</summary>
        private int _count;

        /// <summary>Drains oversized messages through the next newline.</summary>
        /// <param name="token">Shutdown.</param>
        /// <returns>The bounded line or null on EOF.</returns>
        internal async Task<string?> ReadAsync(CancellationToken token)
        {
            var line = new StringBuilder();
            while (true)
            {
                if (_index == _count)
                {
                    _count = await input.ReadAsync(_buffer.AsMemory(), token).ConfigureAwait(false);
                    _index = 0;
                    if (_count == 0)
                    {
                        return line.Length == 0 ? null : line.ToString();
                    }
                }

                var character = _buffer[_index];
                _index++;
                if (character == '\n')
                {
                    return line.ToString();
                }

                if (line.Length <= MaximumLine)
                {
                    _ = line.Append(character);
                }
            }
        }
    }
}
