// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace AgentGrid.Engine.Browser;

/// <summary>Multiplexes commands and ordered events on an owned local Chromium connection.</summary>
internal sealed class BrowserWire : IAsyncDisposable
{
    /// <summary>Maximum accepted message size.</summary>
    private const int MaximumMessageBytes = 16 * 1024 * 1024;

    /// <summary>Reusable receive buffer size.</summary>
    private const int ReceiveChunkBytes = 16 * 1024;

    /// <summary>Connection state diagnostic without endpoint details.</summary>
    private const string UnavailableMessage = "The browser connection is unavailable.";

    /// <summary>Protects lifecycle transitions.</summary>
    private readonly Lock _gate = new();

    /// <summary>Owns the transport.</summary>
    private readonly ClientWebSocket _socket = new();

    /// <summary>Cancels transport work on shutdown.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Serializes socket sends.</summary>
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    /// <summary>Tracks callers awaiting responses.</summary>
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();

    /// <summary>Bounds queued notifications independently of socket reads.</summary>
    private readonly Channel<(string Method, JsonElement Parameters, string? SessionId)> _events =
        Channel.CreateBounded<(string Method, JsonElement Parameters, string? SessionId)>(new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.Wait,
        });

    /// <summary>Completes after all public operations unwind on shutdown.</summary>
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Background receive operation.</summary>
    private Task? _reader;

    /// <summary>Monotonic command identifier.</summary>
    private long _nextId;

    /// <summary>Number of active connection and command operations.</summary>
    private int _operations;

    /// <summary>Whether resource disposal has completed.</summary>
    private bool _disposed;

    /// <summary>Whether connection has been attempted.</summary>
    private bool _started;

    /// <summary>Whether the wire is closed.</summary>
    private bool _closed;

    /// <summary>Gets or sets the callback delivered in receive order away from the socket reader.</summary>
    internal Action<string, JsonElement, string?>? Received { get; set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        Stop();
        await _drained.Task.ConfigureAwait(false);
        Task? reader;
        lock (_gate)
        {
            reader = _reader;
        }

        if (reader is not null)
        {
            await reader.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _socket.Dispose();
            _sendGate.Dispose();
            _lifetime.Dispose();
        }
    }

    /// <summary>Connects once to a loopback WebSocket endpoint owned by the caller.</summary>
    /// <param name="address">The owned browser endpoint.</param>
    /// <param name="token">Cancellation for connection establishment.</param>
    /// <returns>The connection operation.</returns>
    /// <exception cref="ArgumentException">The endpoint is not a numeric loopback WebSocket address.</exception>
    /// <exception cref="ArgumentNullException">The endpoint is null.</exception>
    /// <exception cref="IOException">The transport is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    internal async Task ConnectAsync(Uri address, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!IsLoopbackEndpoint(address))
        {
            throw new ArgumentException("An owned loopback WebSocket endpoint is required.", nameof(address));
        }

        lock (_gate)
        {
            if (_started || _closed)
            {
                throw new IOException(UnavailableMessage);
            }

            _started = true;
            _operations++;
            _socket.Options.Proxy = null;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        try
        {
            await _socket.ConnectAsync(address, linked.Token).ConfigureAwait(false);
            lock (_gate)
            {
                if (_closed)
                {
                    throw new IOException(UnavailableMessage);
                }

                _reader = ReadAsync();
                _ = Task.Run(DispatchAsync, CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Stop();
            throw;
        }
        catch (Exception exception) when (exception is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            Stop();
            throw new IOException("The browser connection could not be established.");
        }
        finally
        {
            EndOperation();
        }
    }

    /// <summary>Sends a command and awaits its matching response.</summary>
    /// <param name="method">The CDP command name.</param>
    /// <param name="parameters">Optional command parameters.</param>
    /// <param name="sessionId">The flattened session, or null for the browser.</param>
    /// <param name="token">Cancellation for this command.</param>
    /// <returns>A detached result element.</returns>
    /// <exception cref="ArgumentException">The command name is blank.</exception>
    /// <exception cref="ArgumentNullException">The command name is null.</exception>
    /// <exception cref="IOException">The transport or command failed.</exception>
    /// <exception cref="OperationCanceledException">The command was canceled.</exception>
    internal async Task<JsonElement> CallAsync(string method, JsonObject? parameters, string? sessionId, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        token.ThrowIfCancellationRequested();
        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_closed || _socket.State != WebSocketState.Open)
            {
                throw new IOException(UnavailableMessage);
            }

            _pending[id] = completion;
            _operations++;
        }

        try
        {
            var buffer = new ArrayBufferWriter<byte>();
            await using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", id);
                writer.WriteString("method", method);
                if (parameters is not null)
                {
                    writer.WritePropertyName("params");
                    parameters.WriteTo(writer);
                }

                if (sessionId is not null)
                {
                    writer.WriteString("sessionId", sessionId);
                }

                writer.WriteEndObject();
            }

            await SendAsync(buffer.WrittenMemory, token).ConfigureAwait(false);

            return await completion.Task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            Stop();
            throw new IOException("The browser connection was closed.");
        }
        finally
        {
            _ = _pending.TryRemove(id, out _);
            EndOperation();
        }
    }

    /// <summary>Checks the endpoint without DNS resolution.</summary>
    /// <param name="address">The requested endpoint.</param>
    /// <returns>Whether it names a local WebSocket endpoint.</returns>
    private static bool IsLoopbackEndpoint(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == "ws"
        && string.IsNullOrEmpty(address.UserInfo) && string.IsNullOrEmpty(address.Fragment)
        && IPAddress.TryParse(address.DnsSafeHost, out var ip) && IPAddress.IsLoopback(ip);

    /// <summary>Serializes a complete command send.</summary>
    /// <param name="payload">The UTF-8 command bytes.</param>
    /// <param name="token">Cancellation before sending.</param>
    /// <returns>The send operation.</returns>
    private async Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken token)
    {
        await _sendGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            await _socket.SendAsync(payload, WebSocketMessageType.Text, true, _lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            _ = _sendGate.Release();
        }
    }

    /// <summary>Receives bounded messages until closure.</summary>
    /// <returns>The reader operation.</returns>
    private async Task ReadAsync()
    {
        var chunk = new byte[ReceiveChunkBytes];
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                var message = new ArrayBufferWriter<byte>();
                ValueWebSocketReceiveResult received;
                do
                {
                    received = await _socket.ReceiveAsync(chunk.AsMemory(), _lifetime.Token).ConfigureAwait(false);
                    if (received.MessageType != WebSocketMessageType.Text || received.Count > MaximumMessageBytes - message.WrittenCount)
                    {
                        return;
                    }

                    message.Write(chunk.AsSpan(0, received.Count));
                }
                while (!received.EndOfMessage);

                using var document = JsonDocument.Parse(message.WrittenMemory);
                Handle(document.RootElement);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or JsonException or IOException or InvalidOperationException or OperationCanceledException or ObjectDisposedException)
        {
            // Peer payloads and endpoint details never enter observable diagnostics.
        }
        finally
        {
            Stop();
        }
    }

    /// <summary>Routes a parsed response or notification.</summary>
    /// <param name="message">The complete protocol message.</param>
    /// <exception cref="IOException">The payload or event queue is invalid.</exception>
    private void Handle(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object)
        {
            throw new IOException("The browser sent an invalid response.");
        }

        if (message.TryGetProperty("id", out var idNode) && idNode.TryGetInt64(out var id))
        {
            CompleteResponse(message, id);
            return;
        }

        if (!message.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String)
        {
            return;
        }

        using var empty = JsonDocument.Parse("{}");
        var parameters = message.TryGetProperty("params", out var value) ? value.Clone() : empty.RootElement.Clone();
        var sessionId = message.TryGetProperty("sessionId", out var session) && session.ValueKind == JsonValueKind.String ? session.GetString() : null;
        if (!_events.Writer.TryWrite((method.GetString()!, parameters, sessionId)))
        {
            throw new IOException("The browser event queue is full.");
        }
    }

    /// <summary>Completes one command without exposing browser diagnostics.</summary>
    /// <param name="message">The response payload.</param>
    /// <param name="id">The command identifier.</param>
    private void CompleteResponse(JsonElement message, long id)
    {
        if (!_pending.TryRemove(id, out var completion))
        {
            return;
        }

        if (message.TryGetProperty("error", out _))
        {
            _ = completion.TrySetException(new IOException("The browser command failed."));
        }
        else if (message.TryGetProperty("result", out var result))
        {
            _ = completion.TrySetResult(result.Clone());
        }
        else
        {
            _ = completion.TrySetException(new IOException("The browser response was invalid."));
        }
    }

    /// <summary>Delivers ordered events away from the receive loop.</summary>
    /// <returns>The dispatch operation.</returns>
    private async Task DispatchAsync()
    {
        await foreach (var item in _events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var handlers = Received;
            if (handlers is null)
            {
                continue;
            }

            foreach (var callback in handlers.GetInvocationList())
            {
                try
                {
                    var handler = (Action<string, JsonElement, string?>)callback;
                    handler(item.Method, item.Parameters, item.SessionId);
                }
                catch (Exception)
                {
                    Stop();
                }
            }
        }
    }

    /// <summary>Releases one lifecycle operation.</summary>
    private void EndOperation()
    {
        lock (_gate)
        {
            _operations--;
            if (_closed && _operations == 0)
            {
                _ = _drained.TrySetResult();
            }
        }
    }

    /// <summary>Closes the transport and completes all waiting commands.</summary>
    private void Stop()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            if (_operations == 0)
            {
                _ = _drained.TrySetResult();
            }

            _lifetime.Cancel();
            _socket.Abort();
            foreach (var pair in _pending)
            {
                if (_pending.TryRemove(pair.Key, out var completion))
                {
                    _ = completion.TrySetException(new IOException("The browser connection was closed."));
                }
            }

            _ = _events.Writer.TryComplete();
        }
    }
}
