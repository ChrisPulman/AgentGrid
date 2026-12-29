// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;
using AgentGrid.Core.Security;

namespace AgentGrid.Core.Client;

/// <summary>Exchanges bounded browser requests with a consenting local owner.</summary>
internal static class BrowserPipe
{
    /// <summary>Maximum encoded request size.</summary>
    internal const int MaximumRequest = 8192;

    /// <summary>Maximum encoded response size.</summary>
    internal const int MaximumResponse = 6 * 1024 * 1024;

    /// <summary>Bound for connecting or presenting the initial request.</summary>
    private const int ConnectionMilliseconds = 5_000;

    /// <summary>Maximum duration of an exchange.</summary>
    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(90);

    /// <summary>Successful response marker.</summary>
    private static readonly byte[] _success = [1];

    /// <summary>Calls the selected local browser relay once.</summary>
    /// <param name="pipe">Random endpoint identifier in GUID N format.</param>
    /// <param name="secret">Ephemeral relay credential.</param>
    /// <param name="request">Browser request JSON.</param>
    /// <param name="token">Caller cancellation.</param>
    /// <returns>Browser response JSON.</returns>
    /// <exception cref="IOException">The exchange failed or expired.</exception>
    /// <exception cref="InvalidOperationException">The relay refused the request.</exception>
    internal static async Task<string> CallAsync(string pipe, string secret, string request, CancellationToken token)
    {
        var name = Name(pipe);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_deadline);
        try
        {
            await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(ConnectionMilliseconds, deadline.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(client, secret, McpPipeFrame.MaximumToken, deadline.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(client, request, MaximumRequest, deadline.Token).ConfigureAwait(false);
            await client.FlushAsync(deadline.Token).ConfigureAwait(false);
            var state = new byte[1];
            await client.ReadExactlyAsync(state, deadline.Token).ConfigureAwait(false);
            if (state[0] == 0)
            {
                await ConfirmDisconnectAsync(client, deadline.Token).ConfigureAwait(false);
                throw new InvalidOperationException("The browser relay refused the request.");
            }

            if (state[0] != 1)
            {
                throw new IOException("Invalid browser relay response.");
            }

            var response = await McpPipeFrame.ReadAsync(client, MaximumResponse, deadline.Token).ConfigureAwait(false);
            await ConfirmDisconnectAsync(client, deadline.Token).ConfigureAwait(false);
            return response;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("The browser relay exchange timed out.");
        }
        catch (Exception error) when (McpPipeFrame.IsTransport(error) || error is TimeoutException)
        {
            throw new IOException("The browser relay exchange could not be confirmed.");
        }
    }

    /// <summary>Retains exclusive endpoint ownership until shutdown.</summary>
    /// <param name="pipe">Random endpoint identifier in GUID N format.</param>
    /// <param name="secret">Ephemeral relay credential.</param>
    /// <param name="dispatch">Consenting owner's browser operation.</param>
    /// <param name="ready">Called after exclusive endpoint reservation.</param>
    /// <param name="token">Owner lifetime.</param>
    /// <returns>The server lifetime.</returns>
    internal static async Task ServeAsync(string pipe, string secret, Func<string, CancellationToken, Task<string>> dispatch, Func<Task> ready, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(ready);
        await using var server = new NamedPipeServerStream(
            Name(pipe),
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);

        // The first request uses the same TLS writer as the readiness frame.
        await ready().ConfigureAwait(false);
        while (!token.IsCancellationRequested)
        {
            try
            {
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(_deadline);
                await ExchangeAsync(server, secret, dispatch, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (McpPipeFrame.IsTransport(error) || error is OperationCanceledException)
            {
                // Invalid, disconnected, and expired requests cannot retain the endpoint.
            }
            finally
            {
                if (server.IsConnected)
                {
                    server.Disconnect();
                }
            }
        }
    }

    /// <summary>Waits until the server releases this connection before another caller can connect.</summary>
    /// <param name="pipe">Connected caller stream.</param>
    /// <param name="token">Exchange lifetime.</param>
    /// <returns>The confirmed connection shutdown.</returns>
    /// <exception cref="IOException">The server sent unexpected trailing data.</exception>
    private static async Task ConfirmDisconnectAsync(Stream pipe, CancellationToken token)
    {
        if (await pipe.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0)
        {
            throw new IOException("Invalid browser relay response.");
        }
    }

    /// <summary>Authenticates before dispatch and watches the caller's connection.</summary>
    /// <param name="pipe">Connected stream.</param>
    /// <param name="secret">Expected credential.</param>
    /// <param name="dispatch">Browser operation.</param>
    /// <param name="token">Exchange lifetime.</param>
    /// <returns>The exchange.</returns>
    /// <exception cref="IOException">The grant ended during dispatch.</exception>
    private static async Task ExchangeAsync(Stream pipe, string secret, Func<string, CancellationToken, Task<string>> dispatch, CancellationToken token)
    {
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
        handshake.CancelAfter(ConnectionMilliseconds);
        var credential = await McpPipeFrame.ReadAsync(pipe, McpPipeFrame.MaximumToken, handshake.Token).ConfigureAwait(false);
        var request = await McpPipeFrame.ReadAsync(pipe, MaximumRequest, handshake.Token).ConfigureAwait(false);
        handshake.CancelAfter(Timeout.Infinite);
        if (!Secrets.AreEqual(Secrets.Hash(credential), Secrets.Hash(secret)))
        {
            await pipe.WriteAsync(new byte[1], token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
            return;
        }

        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var monitoring = CancellationTokenSource.CreateLinkedTokenSource(token);
        var disconnected = WatchDisconnectAsync(pipe, operation.Cancel, monitoring.Token);
        try
        {
            string result;
            try
            {
                result = await dispatch(request, operation.Token).WaitAsync(operation.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException || !operation.IsCancellationRequested)
            {
                throw new IOException("The browser session ended during the request.", error);
            }

            await pipe.WriteAsync(_success, operation.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(pipe, result, MaximumResponse, operation.Token).ConfigureAwait(false);
            await pipe.FlushAsync(operation.Token).ConfigureAwait(false);
        }
        finally
        {
            await monitoring.CancelAsync().ConfigureAwait(false);
            await disconnected.ConfigureAwait(false);
        }
    }

    /// <summary>Cancels a pending browser operation when the CLI closes or sends excess data.</summary>
    /// <param name="pipe">Connected stream.</param>
    /// <param name="cancel">Cancels the pending operation.</param>
    /// <param name="token">Monitor lifetime.</param>
    /// <returns>The monitor.</returns>
    private static async Task WatchDisconnectAsync(Stream pipe, Action cancel, CancellationToken token)
    {
        try
        {
            _ = await pipe.ReadAsync(new byte[1], token).ConfigureAwait(false);
            cancel();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The exchange completed or the owner stopped.
        }
        catch (IOException)
        {
            cancel();
        }
    }

    /// <summary>Converts a strict random identifier into an isolated endpoint name.</summary>
    /// <param name="pipe">GUID N identifier.</param>
    /// <returns>The local endpoint name.</returns>
    /// <exception cref="ArgumentException">The identifier is malformed.</exception>
    private static string Name(string pipe)
    {
        if (!Guid.TryParseExact(pipe, "N", out _))
        {
            throw new ArgumentException("Invalid browser endpoint identifier.", nameof(pipe));
        }

        return $"ag-browser-{pipe}";
    }
}
