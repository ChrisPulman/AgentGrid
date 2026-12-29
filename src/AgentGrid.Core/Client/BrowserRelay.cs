// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Threading.Channels;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Relays browser requests through a dedicated paired, pinned TLS connection.</summary>
internal static class BrowserRelay
{
    /// <summary>Maximum encoded request size.</summary>
    internal const int MaximumRequest = 8192;

    /// <summary>Maximum encoded screenshot or observation reply size.</summary>
    internal const int MaximumReply = 6 * 1024 * 1024;

    /// <summary>Publishes a node-local pipe and serves its requests on the Master.</summary>
    /// <param name="endpoint">Pinned paired node.</param>
    /// <param name="pipe">Random pipe name.</param>
    /// <param name="secret">Ephemeral pipe credential.</param>
    /// <param name="dispatch">Master browser dispatcher.</param>
    /// <param name="ready">Called after the node listener is ready.</param>
    /// <param name="token">Grant lifetime.</param>
    /// <param name="selection">Optional captured task and exact approved device.</param>
    /// <returns>The relay lifetime.</returns>
    /// <exception cref="IOException">The node refused the browser grant.</exception>
    internal static async Task RunAsync(
        NodeEndpoint endpoint,
        string pipe,
        string secret,
        Func<string, CancellationToken, Task<string>> dispatch,
        Action ready,
        CancellationToken token,
        (Guid Task, TaskDevice Device)? selection = null)
    {
        McpPipeFrame.RequireName(pipe);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int setupSeconds = 10;
        setup.CancelAfter(TimeSpan.FromSeconds(setupSeconds));
        await using var channel = await HostFinder.FindAsync(endpoint, setup.Token).ConfigureAwait(false);
        var stream = channel.Stream;
        var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
        await Handshake.SendAsync(stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, setup.Token).ConfigureAwait(false);
        if ((await Handshake.ReadAsync(stream, setup.Token).ConfigureAwait(false)).Kind != MessageKind.Welcome)
        {
            throw new IOException("The node declined browser access.");
        }

        await Handshake.SendAsync(
            stream,
            MessageKind.BrowserRequest,
            (pipe, secret, selection),
            static (buffer, state) =>
            {
                buffer.WriteString(state.pipe);
                buffer.WriteString(state.secret);
                if (state.selection is { } choice)
                {
                    buffer.WriteGuid(choice.Task);
                    buffer.WriteGuid(choice.Device.HostId);
                    buffer.WriteString(choice.Device.TargetId);
                }
            },
            setup.Token).ConfigureAwait(false);
        var answer = await Handshake.ReadAsync(stream, setup.Token).ConfigureAwait(false);
        if (answer.Kind != MessageKind.PreviewReady || answer.Payload.Length != 0)
        {
            throw new IOException("The node browser listener is unavailable.");
        }

        setup.CancelAfter(Timeout.InfiniteTimeSpan);
        ready();
        await ServeRequestsAsync(stream, dispatch, token).ConfigureAwait(false);
    }

    /// <summary>Executes serialized requests while watching for remote cancellation.</summary>
    /// <param name="stream">Authenticated duplex stream.</param>
    /// <param name="dispatch">Master dispatcher.</param>
    /// <param name="token">Grant lifetime.</param>
    /// <returns>The request loop.</returns>
    /// <exception cref="InvalidDataException">The peer pipelined requests.</exception>
    internal static async Task ServeRequestsAsync(Stream stream, Func<string, CancellationToken, Task<string>> dispatch, CancellationToken token)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        var next = McpPipeFrame.ReadAsync(stream, MaximumRequest, ending.Token);
        try
        {
            while (true)
            {
                // Some transports only finish a pending read once disposed in the finally block.
                var request = await next.WaitAsync(ending.Token).ConfigureAwait(false);
                ending.Token.ThrowIfCancellationRequested();
                next = McpPipeFrame.ReadAsync(stream, MaximumRequest, ending.Token);
                var reply = dispatch(request, ending.Token).WaitAsync(ending.Token);
                if (await Task.WhenAny(reply, next).ConfigureAwait(false) == next)
                {
                    await ending.CancelAsync().ConfigureAwait(false);
                    await FinishAsync(reply).ConfigureAwait(false);
                    _ = await next.ConfigureAwait(false);
                    throw new InvalidDataException("Browser requests must be serialized.");
                }

                await McpPipeFrame.WriteAsync(stream, await reply.ConfigureAwait(false), MaximumReply, ending.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await ending.CancelAsync().ConfigureAwait(false);
            await stream.DisposeAsync().ConfigureAwait(false);
            await FinishAsync(next).ConfigureAwait(false);
        }
    }

    /// <summary>Runs a node-local listener until the Master or CLI closes the grant.</summary>
    /// <param name="stream">Authenticated Master stream.</param>
    /// <param name="pipe">Random local endpoint.</param>
    /// <param name="secret">Ephemeral credential.</param>
    /// <param name="token">Connection lifetime.</param>
    /// <returns>The listener lifetime.</returns>
    internal static async Task ServeNodeAsync(Stream stream, string pipe, string secret, CancellationToken token)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        var replies = Channel.CreateBounded<string>(1);
        var receive = ReceiveAsync(stream, replies.Writer, ending.Token);
        var listener = BrowserPipe.ServeAsync(
            pipe,
            secret,
            async (request, cancellation) =>
            {
                await using var registration = cancellation.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), ending);
                await McpPipeFrame.WriteAsync(stream, request, MaximumRequest, ending.Token).ConfigureAwait(false);
                return await replies.Reader.ReadAsync(ending.Token).ConfigureAwait(false);
            },
            () => Handshake.SendAsync(stream, MessageKind.PreviewReady, 0, static (_, _) => { }, ending.Token),
            ending.Token);
        try
        {
            var completed = await Task.WhenAny(listener, receive).WaitAsync(ending.Token).ConfigureAwait(false);
            if (completed == listener)
            {
                await listener.ConfigureAwait(false);
            }
        }
        finally
        {
            await ending.CancelAsync().ConfigureAwait(false);
            await stream.DisposeAsync().ConfigureAwait(false);
            _ = replies.Writer.TryComplete();
            await FinishAsync(listener).ConfigureAwait(false);
            await FinishAsync(receive).ConfigureAwait(false);
        }
    }

    /// <summary>Reads replies even while the local listener is idle.</summary>
    /// <param name="stream">Master stream.</param>
    /// <param name="writer">Reply queue.</param>
    /// <param name="token">Shared listener lifetime.</param>
    /// <returns>The reader lifetime.</returns>
    private static async Task ReceiveAsync(Stream stream, ChannelWriter<string> writer, CancellationToken token)
    {
        while (true)
        {
            var reply = await McpPipeFrame.ReadAsync(stream, MaximumReply, token).ConfigureAwait(false);
            await writer.WriteAsync(reply, token).ConfigureAwait(false);
        }
    }

    /// <summary>Observes a task after its connection has been cancelled.</summary>
    /// <param name="task">Ending transport operation.</param>
    /// <returns>Completion of cleanup.</returns>
    private static async Task FinishAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception error) when (McpPipeFrame.IsTransport(error) || error is OperationCanceledException or ObjectDisposedException)
        {
            // Closing either endpoint is the grant's cancellation signal.
        }
    }
}
