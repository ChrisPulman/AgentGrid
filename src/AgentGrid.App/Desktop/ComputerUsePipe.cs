// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Desktop;

/// <summary>Uses a private, one-operation MCP stdio connection to the verified testing profile.</summary>
internal static class ComputerUsePipe
{
    /// <summary>Maximum response bytes.</summary>
    private const int Limit = 96 * 1024 * 1024;

    /// <summary>Stream buffer size.</summary>
    private const int Chunk = 16_384;

    /// <summary>Tool call identifier.</summary>
    private const int CallId = 2;

    /// <summary>Negotiated protocol version.</summary>
    private const string Version = "2025-03-26";

    /// <summary>Client handshake.</summary>
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"AgentGrid","version":"1"}}}""";

    /// <summary>Handshake acknowledgement.</summary>
    private const string Ready = """{"jsonrpc":"2.0","method":"notifications/initialized"}""";

    /// <summary>Invokes one known tool without a shell, config files or provider credentials.</summary>
    /// <param name="tool">Tool chosen by the Master.</param>
    /// <param name="arguments">Writes the target fields.</param>
    /// <param name="token">Review lifetime.</param>
    /// <returns>The validated tool JSON.</returns>
    /// <exception cref="InvalidOperationException">The bundled service could not be started safely.</exception>
    internal static async Task<JsonElement> CallAsync(string tool, Action<Utf8JsonWriter> arguments, CancellationToken token)
    {
        try
        {
            var frame = Request(tool, arguments);
            var path = await ComputerUseBundle.GetPathAsync(token).ConfigureAwait(false);
            return await ExchangeAsync(path, frame, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException or InvalidDataException
            or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
        {
            throw new InvalidOperationException("Application testing could not start safely. Verify the installation and refresh the selected target.", error);
        }
    }

    /// <summary>Starts with a minimal environment in the private bundle folder.</summary>
    /// <param name="path">Verified executable.</param>
    /// <returns>The child configuration.</returns>
    internal static ProcessStartInfo Prepare(string path)
    {
        var start = new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        start.ArgumentList.Add("--agentgrid-testing");
        start.Environment.Clear();
        start.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = start.WorkingDirectory;
        foreach (var key in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE", "LOCALAPPDATA", "LANG", "SystemDrive" })
        {
            if (Environment.GetEnvironmentVariable(key) is { } value)
            {
                start.Environment[key] = value;
            }
        }

        return start;
    }

    /// <summary>Parses a bounded JSON-RPC response without logging images or page content.</summary>
    /// <param name="stream">Standard output.</param>
    /// <param name="id">Expected request.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>Result data.</returns>
    /// <exception cref="InvalidDataException">Unexpected response.</exception>
    internal static async Task<JsonElement> ResponseAsync(Stream stream, int id, CancellationToken token)
    {
        var buffer = new ArrayBufferWriter<byte>(Chunk);
        while (buffer.WrittenCount < Limit)
        {
            var block = buffer.GetMemory(Chunk)[..Chunk];
            var read = await stream.ReadAsync(block, token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffer.Advance(read);
            if (block.Span[read - 1] != '\n')
            {
                continue;
            }

            using var response = JsonDocument.Parse(buffer.WrittenMemory);
            var root = response.RootElement;
            if (root.TryGetProperty(nameof(id), out var number) && number.GetInt32() == id && root.TryGetProperty("result", out var value))
            {
                return value.Clone();
            }

            break;
        }

        throw new InvalidDataException("Unexpected testing server reply.");
    }

    /// <summary>Returns only structured content from a successful action.</summary>
    /// <param name="result">MCP result.</param>
    /// <returns>Tool JSON.</returns>
    /// <exception cref="InvalidOperationException">The server rejected an unsafe or stale request.</exception>
    internal static JsonElement Content(JsonElement result)
    {
        if ((result.TryGetProperty("isError", out var error) && error.GetBoolean()) || !result.TryGetProperty("content", out var content) || content.GetArrayLength() != 1)
        {
            throw new InvalidOperationException("Cannot safely use the target. Check the test port, close sensitive fields and refresh before trying again.");
        }

        using var data = JsonDocument.Parse(content[0].GetProperty("text").GetString()!);
        return data.RootElement.Clone();
    }

    /// <summary>Builds the sole permitted call in this process.</summary>
    /// <param name="tool">Name in the restricted profile.</param>
    /// <param name="arguments">Owner-approved fields.</param>
    /// <returns>One MCP frame.</returns>
    private static string Request(string tool, Action<Utf8JsonWriter> arguments)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WriteString("jsonrpc", "2.0");
        writer.WriteNumber("id", CallId);
        writer.WriteString("method", "tools/call");
        writer.WriteStartObject("params");
        writer.WriteString("name", tool);
        writer.WriteStartObject("arguments");
        arguments(writer);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>Performs the handshake and one request under a shared deadline.</summary>
    /// <param name="path">Absolute executable.</param>
    /// <param name="request">Serialized request.</param>
    /// <param name="token">Review lifetime.</param>
    /// <returns>Tool content.</returns>
    /// <exception cref="InvalidDataException">The child failed the protocol handshake.</exception>
    private static async Task<JsonElement> ExchangeAsync(string path, string request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int TimeoutSeconds = 30;
        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        var cancellation = timeout.Token;
        cancellation.ThrowIfCancellationRequested();
        using var process = Process.Start(Prepare(path)) ?? throw new InvalidDataException();
        try
        {
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
            var input = process.StandardInput;
            var output = process.StandardOutput.BaseStream;
            await input.WriteLineAsync(Initialize.AsMemory(), cancellation).ConfigureAwait(false);
            var hello = await ResponseAsync(output, 1, cancellation).ConfigureAwait(false);
            if (!hello.TryGetProperty("protocolVersion", out var version) || version.GetString() != Version)
            {
                throw new InvalidDataException();
            }

            await input.WriteLineAsync(Ready.AsMemory(), cancellation).ConfigureAwait(false);
            await input.WriteLineAsync(request.AsMemory(), cancellation).ConfigureAwait(false);
            var result = await ResponseAsync(output, CallId, cancellation).ConfigureAwait(false);
            input.Close();
            await process.WaitForExitAsync(cancellation).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            return Content(result);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
