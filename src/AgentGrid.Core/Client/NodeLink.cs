// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Core.Client;

/// <summary>Keeps a master connected to one node and exposes the node's state as signals.</summary>
/// <param name="endpoint">The node.</param>
/// <param name="observer">Receives run events.</param>
/// <param name="timeProvider">The clock used between attempts.</param>
internal sealed class NodeLink(
    NodeEndpoint endpoint,
    IRunObserver observer,
    TimeProvider timeProvider) : IAsyncDisposable
{
    /// <summary>The longest wait after a refusal, in seconds.</summary>
    private const int MaxRefusedDelaySeconds = 5;

    /// <summary>The longest wait between attempts, in seconds.</summary>
    private const int MaxDelaySeconds = 30;

    /// <summary>How much longer each wait is than the one before.</summary>
    private const int DelayGrowth = 2;

    /// <summary>How long a silent node is trusted. Nodes report their load every second.</summary>
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(20);

    /// <summary>Stops the link.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The calls that wait for a reply.</summary>
    private readonly CallTable _calls = new();

    /// <summary>The state of the link.</summary>
    private readonly StateSignal<LinkStatus> _link = new(default);

    /// <summary>The node's identity.</summary>
    private readonly StateSignal<NodeIdentity?> _identity = new(null);

    /// <summary>The node's load.</summary>
    private readonly StateSignal<NodeStatus> _status = new(default);

    /// <summary>The node's limits.</summary>
    private readonly StateSignal<NodeLimits?> _limits = new(null);

    /// <summary>The node's agents.</summary>
    private readonly StateSignal<AgentInstallation[]> _catalog = new([]);

    /// <summary>The sender of the current connection.</summary>
    private volatile FrameSender? _sender;

    /// <summary>The addresses the node had last. They change when a router or a network gives it another one.</summary>
    private string[] _addresses = [];

    /// <summary>The loop that keeps the link alive.</summary>
    private Task _loop = Task.CompletedTask;

    /// <summary>Gets the state of the link.</summary>
    public IObservable<LinkStatus> Link => _link;

    /// <summary>Gets the node's identity once it is known.</summary>
    public IObservable<NodeIdentity?> Identity => _identity;

    /// <summary>Gets the node's load.</summary>
    public IObservable<NodeStatus> Status => _status;

    /// <summary>Gets the limits in force on the node.</summary>
    public IObservable<NodeLimits?> Limits => _limits;

    /// <summary>Gets the agents the node publishes.</summary>
    public IObservable<AgentInstallation[]> Catalog => _catalog;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _stop.Dispose();
        _link.Dispose();
        _identity.Dispose();
        _status.Dispose();
        _limits.Dispose();
        _catalog.Dispose();
    }

    /// <summary>Starts connecting.</summary>
    internal void Start() => _loop = Task.Run(RunAsync);

    /// <summary>Starts a run.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool StartRun(RunRequest request) => TrySend(MessageKind.StartRun, request, WireCodec.WriteRequest);

    /// <summary>Stops a run.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool CancelRun(Guid runId) => TrySend(MessageKind.CancelRun, runId, static (buffer, id) => buffer.WriteGuid(id));

    /// <summary>Removes a finished run from the node.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool ForgetRun(Guid runId) => TrySend(MessageKind.ForgetRun, runId, static (buffer, id) => buffer.WriteGuid(id));

    /// <summary>Replays a run from an event and follows it.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="afterSequence">The last event already seen, or zero.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool AttachRun(Guid runId, uint afterSequence) => TrySend(
        MessageKind.AttachRun,
        (runId, afterSequence),
        static (buffer, state) =>
        {
            buffer.WriteGuid(state.runId);
            buffer.WriteVarint(state.afterSequence);
        });

    /// <summary>Answers an approval.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="approvalId">The approval.</param>
    /// <param name="allowed">The answer.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool ResolveApproval(Guid runId, int approvalId, bool allowed) => TrySend(
        MessageKind.ResolveApproval,
        (runId, approvalId, allowed),
        static (buffer, state) =>
        {
            buffer.WriteGuid(state.runId);
            buffer.WriteCount(state.approvalId);
            buffer.WriteBoolean(state.allowed);
        });

    /// <summary>Changes the node's limits, which the node combines with its own.</summary>
    /// <param name="limits">The limits.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SetLimits(NodeLimits limits) => TrySend(MessageKind.SetLimits, limits, WireCodec.WriteLimits);

    /// <summary>Asks the host to lead a task.</summary>
    /// <param name="request">The task.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool StartTask(TaskRequest request) => SendJson(MessageKind.StartTask, request, ControlJsonContext.Default.TaskRequest);

    /// <summary>Tells the host about the other hosts.</summary>
    /// <param name="members">The other hosts.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SetGrid(GridMember[] members) => SendJson(MessageKind.SetGrid, members, ControlJsonContext.Default.GridMemberArray);

    /// <summary>Gives the host the state of a task.</summary>
    /// <param name="checkpoint">The encoded state.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SendCheckpoint(ReadOnlyMemory<byte> checkpoint) => TrySend(MessageKind.Checkpoint, checkpoint, static (buffer, bytes) => buffer.WriteRaw(bytes.Span));

    /// <summary>Asks the node to look for agents again.</summary>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool RefreshCatalog() => TrySend(MessageKind.RefreshCatalog, 0, static (_, _) => { });

    /// <summary>Asks the host for something.</summary>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="call">What to ask for.</param>
    /// <param name="state">The state for the writer.</param>
    /// <param name="write">Writes the question.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The reply.</returns>
    /// <exception cref="IOException">The host is not connected, was lost or reported a problem.</exception>
    internal async Task<byte[]> CallAsync<TState>(HostCall call, TState state, Action<FrameBuffer, TState> write, CancellationToken cancellationToken)
    {
        var reply = _calls.Add(out var id);
        var isSent = TrySend(MessageKind.Call, (id, call, state, write), static (buffer, question) =>
        {
            buffer.WriteVarint(question.id);
            buffer.WriteCount((int)question.call);
            question.write(buffer, question.state);
        });
        if (!isSent)
        {
            _calls.Remove(id);
            throw new IOException("The host is not connected.");
        }

        try
        {
            return await reply.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _calls.Remove(id);
        }
    }

    /// <summary>Sends a message as JSON.</summary>
    /// <typeparam name="T">The kind of content.</typeparam>
    /// <param name="kind">The kind of message.</param>
    /// <param name="value">The content.</param>
    /// <param name="type">How to serialize it.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool SendJson<T>(MessageKind kind, T value, JsonTypeInfo<T> type) => TrySend(
        kind,
        JsonSerializer.SerializeToUtf8Bytes(value, type),
        static (buffer, bytes) => buffer.WriteRaw(bytes));

    /// <summary>Shows that a connection is being made, unless the host refused the last one.</summary>
    private void AnnounceAttempt()
    {
        if (_link.Value.State != LinkState.Refused)
        {
            _link.Value = new(LinkState.Connecting, string.Empty);
        }
    }

    /// <summary>Queues a message when the node is connected.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="kind">The message kind.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    /// <returns>Whether the node is connected.</returns>
    private bool TrySend<TState>(MessageKind kind, TState state, Action<FrameBuffer, TState> write)
    {
        var sender = _sender;
        sender?.Send(kind, state, write);
        return sender is not null;
    }

    /// <summary>Connects again and again until stopped.</summary>
    /// <returns>A task that ends with the link.</returns>
    private async Task RunAsync()
    {
        var delay = 1;
        while (!_stop.IsCancellationRequested)
        {
            var reason = string.Empty;
            try
            {
                AnnounceAttempt();
                await using var link = await NodeConnector.ConnectAsync(endpoint.With(_addresses), _stop.Token).ConfigureAwait(false);
                delay = 1;
                await ServeAsync(link).ConfigureAwait(false);
            }
            catch (AuthenticationException exception)
            {
                // The host may learn about this caller later, so a refusal is not final.
                _link.Value = new(LinkState.Refused, exception.Message);
                delay = Math.Min(await WaitAsync(delay).ConfigureAwait(false), MaxRefusedDelaySeconds);
                continue;
            }
            catch (OperationCanceledException)
            {
                reason = "The node stopped responding.";
            }
            catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException or ObjectDisposedException)
            {
                reason = exception.Message;
            }

            _link.Value = new(LinkState.Offline, reason);
            delay = await WaitAsync(delay).ConfigureAwait(false);
        }
    }

    /// <summary>Waits before the next attempt.</summary>
    /// <param name="seconds">The number of seconds.</param>
    /// <returns>The number of seconds to wait next time.</returns>
    private async Task<int> WaitAsync(int seconds)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, _stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return Math.Min(seconds * DelayGrowth, MaxDelaySeconds);
    }

    /// <summary>Reads and writes until the connection breaks.</summary>
    /// <param name="link">The open connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServeAsync(OpenLink link)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var sending = link.Sender.RunAsync(ending.Token);
        try
        {
            _sender = link.Sender;
            _addresses = link.Acceptance.Node.Addresses;
            _identity.Value = link.Acceptance.Node;
            _link.Value = new(LinkState.Online, string.Empty);
            ending.CancelAfter(SilenceLimit);
            while (await link.Reader.ReadAsync(ending.Token).ConfigureAwait(false))
            {
                ending.CancelAfter(SilenceLimit);
                Dispatch(link.Reader.Kind, link.Reader.Payload);
            }
        }
        finally
        {
            _sender = null;
            _calls.Abandon();
            await ending.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Handles a message about the node.</summary>
    /// <param name="kind">The message kind.</param>
    /// <param name="payload">The payload.</param>
    private void Dispatch(MessageKind kind, ReadOnlySpan<byte> payload)
    {
        switch (kind)
        {
            case MessageKind.Status:
                {
                    _status.Value = WireCodec.ReadStatus(payload);
                    break;
                }

            case MessageKind.Catalog:
                {
                    _catalog.Value = WireCodec.ReadCatalog(payload);
                    break;
                }

            case MessageKind.Limits:
                {
                    _limits.Value = WireCodec.ReadLimits(payload);
                    break;
                }

            case MessageKind.Reply:
                {
                    _calls.Complete(payload);
                    break;
                }

            case MessageKind.Runs:
                {
                    observer.OnRuns(WireCodec.ReadRuns(payload));
                    break;
                }

            default:
                {
                    RunEventReader.Dispatch(kind, payload, observer);
                    break;
                }
        }
    }
}
