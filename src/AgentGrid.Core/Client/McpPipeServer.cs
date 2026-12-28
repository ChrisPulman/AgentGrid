// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;

namespace AgentGrid.Core.Client;

/// <summary>Accepts one local request at a time from the current operating system user.</summary>
/// <param name="name">Random endpoint owned by this Master.</param>
/// <param name="dispatch">Checks consent and executes a tool.</param>
internal sealed class McpPipeServer(string name, Func<string, string, string, CancellationToken, Task<string>> dispatch) : IDisposable
{
    /// <summary>Successful frame marker.</summary>
    private static readonly byte[] _success = [1];

    /// <summary>Serializes start and disposal.</summary>
    private readonly Lock _gate = new();

    /// <summary>Ends outstanding connections.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Reserved listener, reused across connections.</summary>
    private NamedPipeServerStream? _pipe;

    /// <summary>Tracks listener lifetime.</summary>
    private Task? _work;

    /// <summary>Whether the server has been disposed.</summary>
    private bool _disposed;

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _ending.Cancel();
            _pipe?.Dispose();
            if (_work is null)
            {
                _ending.Dispose();
            }
            else
            {
                _ = _work.ContinueWith(
                    static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                    _ending,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }

    /// <summary>Reserves the endpoint before returning.</summary>
    /// <exception cref="IOException">The endpoint is already owned or cannot be opened.</exception>
    /// <exception cref="ObjectDisposedException">The server was disposed.</exception>
    internal void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_pipe is not null)
            {
                return;
            }

            McpPipeFrame.RequireName(name);
            try
            {
                _pipe = new(
                    name,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            }
            catch (UnauthorizedAccessException)
            {
                throw new IOException("The MCP endpoint cannot be reserved.");
            }

            _work = ListenAsync(_pipe, _ending.Token);
        }
    }

    /// <summary>Retains endpoint ownership while accepting sequential connections.</summary>
    /// <param name="pipe">Reserved listener.</param>
    /// <param name="token">Master shutdown.</param>
    /// <returns>The listener lifetime.</returns>
    private async Task ListenAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(McpPipeFrame.Deadline);
                await ExchangeAsync(pipe, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (McpPipeFrame.IsTransport(error) || error is OperationCanceledException or ObjectDisposedException)
            {
                // A disconnected or invalid request has no response capability.
            }
            finally
            {
                if (!token.IsCancellationRequested && pipe.IsConnected)
                {
                    pipe.Disconnect();
                }
            }
        }
    }

    /// <summary>Decodes exactly one request and returns a sanitized outcome.</summary>
    /// <param name="pipe">Connected stream.</param>
    /// <param name="token">Exchange deadline.</param>
    /// <returns>The exchange.</returns>
    private async Task ExchangeAsync(Stream pipe, CancellationToken token)
    {
        var credential = await McpPipeFrame.ReadAsync(pipe, McpPipeFrame.MaximumToken, token).ConfigureAwait(false);
        var tool = await McpPipeFrame.ReadAsync(pipe, McpPipeFrame.MaximumTool, token).ConfigureAwait(false);
        var arguments = await McpPipeFrame.ReadAsync(pipe, McpPipeFrame.MaximumBytes, token).ConfigureAwait(false);
        string result;
        try
        {
            result = await dispatch(credential, tool, arguments, token).WaitAsync(token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        {
            await pipe.WriteAsync(new byte[1], token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
            return;
        }

        await pipe.WriteAsync(_success, token).ConfigureAwait(false);
        await McpPipeFrame.WriteAsync(pipe, result, McpPipeFrame.MaximumBytes, token).ConfigureAwait(false);
        await pipe.FlushAsync(token).ConfigureAwait(false);
    }
}
