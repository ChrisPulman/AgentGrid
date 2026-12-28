// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Engine.Memory;

/// <summary>Owns an isolated ReactiveMemory MCP stdio process.</summary>
/// <param name="executable">The installed server executable.</param>
/// <param name="directory">The dedicated storage directory.</param>
internal sealed class MemorySidecar(string executable, string directory) : IAsyncDisposable
{
    /// <summary>The maximum duration of one request.</summary>
    private const int RequestTimeoutSeconds = 30;

    /// <summary>The graceful shutdown interval.</summary>
    private const int ShutdownTimeoutSeconds = 2;

    /// <summary>Serializes requests and process lifecycle changes.</summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Cancels pending requests during disposal.</summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>The owned process.</summary>
    private Process? _process;

    /// <summary>Drains stderr without retaining recalled content.</summary>
    private Task? _stderr;

    /// <summary>The next protocol request identifier.</summary>
    private long _requestId;

    /// <summary>Whether lifecycle teardown completed.</summary>
    private bool _disposed;

    /// <summary>Ensures disposal starts only once.</summary>
    private int _disposeStarted;

    /// <summary>Cancels requests and tears down the owned process.</summary>
    /// <returns>The teardown completion.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            return;
        }

        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _ = _gate.Release();
            _gate.Dispose();
            _shutdown.Dispose();
        }
    }

    /// <summary>Calls one memory tool with a bounded execution time.</summary>
    /// <param name="tool">The registered MCP tool name.</param>
    /// <param name="argumentsJson">The arguments object.</param>
    /// <param name="cancellationToken">The caller cancellation token.</param>
    /// <returns>The combined text response.</returns>
    /// <exception cref="IOException">The sidecar or protocol operation failed.</exception>
    internal async Task<string> CallAsync(string tool, string argumentsJson, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _disposeStarted) != 0)
        {
            throw new IOException("ReactiveMemory sidecar has been disposed.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));
        var entered = false;
        try
        {
            await _gate.WaitAsync(timeout.Token).ConfigureAwait(false);
            entered = true;
            ObjectDisposedException.ThrowIf(_disposed, this);
            await EnsureStartedAsync(timeout.Token).ConfigureAwait(false);
            var parameters = await BuildParametersAsync(tool, argumentsJson).ConfigureAwait(false);
            using var response = await RequestAsync("tools/call", parameters, timeout.Token).ConfigureAwait(false);
            return ReadContent(response.RootElement.GetProperty("result"));
        }
        catch (Exception exception) when (exception is IOException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            if (entered)
            {
                await StopAsync().ConfigureAwait(false);
            }

            throw new IOException("ReactiveMemory sidecar operation failed.", exception);
        }
        finally
        {
            if (entered)
            {
                _ = _gate.Release();
            }
        }
    }

    /// <summary>Adds an explicit server configuration setting.</summary>
    /// <param name="start">The process configuration.</param>
    /// <param name="name">The configuration key.</param>
    /// <param name="value">The configuration value.</param>
    private static void AddSetting(ProcessStartInfo start, string name, string value)
    {
        start.ArgumentList.Add($"--{name}");
        start.ArgumentList.Add(value);
    }

    /// <summary>Builds a tool call without reflection-based serialization.</summary>
    /// <param name="tool">The registered tool name.</param>
    /// <param name="argumentsJson">The serialized arguments object.</param>
    /// <returns>The serialized tool call parameters.</returns>
    /// <exception cref="IOException">The arguments are not a JSON object.</exception>
    private static async Task<string> BuildParametersAsync(string tool, string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        if (arguments.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new IOException("Memory tool arguments must be a JSON object.");
        }

        await using var request = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(request))
        {
            writer.WriteStartObject();
            writer.WriteString("name", tool);
            writer.WritePropertyName("arguments");
            arguments.RootElement.WriteTo(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(request.ToArray());
    }

    /// <summary>Extracts text blocks and rejects server tool errors.</summary>
    /// <param name="result">The tool result.</param>
    /// <returns>The combined text content.</returns>
    /// <exception cref="IOException">The server rejected the tool call.</exception>
    private static string ReadContent(JsonElement result)
    {
        if (result.TryGetProperty("isError", out var error) && error.ValueKind == JsonValueKind.True)
        {
            throw new IOException($"ReactiveMemory rejected the tool call: {result.GetRawText()}");
        }

        var text = new StringBuilder();
        if (!result.TryGetProperty("content", out var content))
        {
            return string.Empty;
        }

        foreach (var item in content.EnumerateArray())
        {
            if (!item.TryGetProperty("type", out var type) || type.GetString() != nameof(text) || !item.TryGetProperty(nameof(text), out var value))
            {
                continue;
            }

            if (text.Length > 0)
            {
                _ = text.AppendLine();
            }

            _ = text.Append(value.GetString());
        }

        return text.ToString();
    }

    /// <summary>Drains diagnostics so the process cannot block on stderr.</summary>
    /// <param name="reader">The diagnostic pipe.</param>
    /// <returns>The drain completion.</returns>
    private static async Task DrainAsync(StreamReader reader)
    {
        try
        {
            var buffer = new char[4096];
            while (await reader.ReadAsync(buffer).ConfigureAwait(false) != 0)
            {
                // Diagnostics are deliberately discarded to avoid retaining task content.
            }
        }
        catch (IOException)
        {
            // The process closes its pipe during shutdown.
        }
    }

    /// <summary>Lazily initializes an isolated stdio server.</summary>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The initialization completion.</returns>
    /// <exception cref="IOException">The server process could not be started.</exception>
    private async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (_process is { HasExited: false })
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        var root = Path.GetFullPath(directory);
        _ = Directory.CreateDirectory(root);
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
        };
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var installation = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(executable)!, "..", "..", ".."));
            start.FileName = MemoryInstaller.Host(installation);
            start.ArgumentList.Add(executable);
            start.Environment["DOTNET_ROOT"] = installation;
            start.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        }

        AddSetting(start, "transport", "stdio");
        AddSetting(start, "ReactiveMemory:CorePath", Path.Combine(root, "core"));
        AddSetting(start, "ReactiveMemory:WalRootPath", Path.Combine(root, "wal"));
        AddSetting(start, "ReactiveMemory:HookStatePath", Path.Combine(root, "hook-state"));
        AddSetting(start, "ReactiveMemory:LocalModel:Enabled", "false");
        _process = Process.Start(start) ?? throw new IOException("Unable to start ReactiveMemory.");
        _stderr = DrainAsync(_process.StandardError);
        const string initializeParameters = "{\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"AgentGrid\",\"version\":\"0.4.0\"}}";
        using var initialized = await RequestAsync("initialize", initializeParameters, cancellationToken).ConfigureAwait(false);
        await _process.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}".AsMemory(), cancellationToken).ConfigureAwait(false);
        await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends one JSON-RPC request and matches its response.</summary>
    /// <param name="method">The protocol method.</param>
    /// <param name="parameters">The serialized parameters.</param>
    /// <param name="cancellationToken">The request deadline.</param>
    /// <returns>The owned response document.</returns>
    /// <exception cref="IOException">The server closed its pipe or returned a protocol error.</exception>
    private async Task<JsonDocument> RequestAsync(string method, string parameters, CancellationToken cancellationToken)
    {
        var process = _process ?? throw new IOException("Memory process is unavailable.");
        var id = ++_requestId;
        var request = $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\",\"params\":{parameters}}}";
        await process.StandardInput.WriteLineAsync(request.AsMemory(), cancellationToken).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new IOException("ReactiveMemory closed its output pipe.");
            var response = JsonDocument.Parse(line);
            if (!response.RootElement.TryGetProperty(nameof(id), out var responseId) || !responseId.TryGetInt64(out var number) || number != id)
            {
                response.Dispose();
                continue;
            }

            if (response.RootElement.TryGetProperty("error", out var error))
            {
                var message = error.GetRawText();
                response.Dispose();
                throw new IOException($"ReactiveMemory protocol error: {message}");
            }

            return response;
        }
    }

    /// <summary>Stops and releases the current process.</summary>
    /// <returns>The process teardown completion.</returns>
    private async Task StopAsync()
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }

        try
        {
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(ShutdownTimeoutSeconds));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }

            if (_stderr is not null)
            {
                await _stderr.ConfigureAwait(false);
            }
        }
        finally
        {
            process.Dispose();
            _stderr = null;
        }
    }
}
