// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Core.Client;

/// <summary>Keeps a master connected to one node and exposes the node's state as signals.</summary>
/// <param name="endpoint">The node.</param>
/// <param name="observer">Receives run events.</param>
/// <param name="timeProvider">The clock used between attempts.</param>
/// <param name="search">Finds the node again when the router has given it another address, or <see langword="null"/>.</param>
internal sealed class NodeLink(
    NodeEndpoint endpoint,
    IRunObserver observer,
    TimeProvider timeProvider,
    INodeSearch? search = null) : IAsyncDisposable
{
    /// <summary>How much longer the wait before each search is than the one before.</summary>
    private const int SearchGrowth = 4;

    /// <summary>The longest wait after a refusal, in seconds.</summary>
    private const int MaxRefusedDelaySeconds = 5;

    /// <summary>The longest wait between attempts, in seconds.</summary>
    private const int MaxDelaySeconds = 30;

    /// <summary>How much longer each wait is than the one before.</summary>
    private const int DelayGrowth = 2;

    /// <summary>How long a node is away before it is looked for. A node that only starts again is back by then.</summary>
    private static readonly TimeSpan FirstSearch = TimeSpan.FromSeconds(10);

    /// <summary>The longest time between two searches. A computer that is off is not there however often one looks.</summary>
    private static readonly TimeSpan LastSearch = TimeSpan.FromMinutes(15);

    /// <summary>How long a call waits for a host that went away.</summary>
    private static readonly TimeSpan CallPatience = TimeSpan.FromMinutes(1);

    /// <summary>Tells the host that a new connection belongs to the same caller, so that it does not do the same call twice.</summary>
    private readonly Guid _id = Guid.NewGuid();

    /// <summary>Stops the link.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The calls that wait for a reply.</summary>
    private readonly CallTable _calls = new();

    /// <summary>Guards what ends the connection.</summary>
    private readonly Lock _endingGate = new();

    /// <summary>The commands that must arrive.</summary>
    private readonly Outbox _outbox = new();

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

    /// <summary>How far the update of the node is.</summary>
    private readonly StateSignal<UpdateStatus> _update = new(UpdateStatus.None);

    /// <summary>The scheduled tasks that the host starts for this master, or <see langword="null"/> until it says so.</summary>
    private readonly StateSignal<ScheduledTask[]?> _agenda = new(null);

    /// <summary>Whether the host has ever told its scheduled tasks.</summary>
    private volatile bool _keepsAgenda;

    /// <summary>Whether the host is connected and too old to start tasks by itself.</summary>
    private volatile bool _lacksAgenda;

    /// <summary>The sender of the current connection.</summary>
    private volatile FrameSender? _sender;

    /// <summary>How to reach the node, as far as this side knows it.</summary>
    private volatile NodeEndpoint _endpoint = endpoint;

    /// <summary>The addresses the node had last. They change when a router or a network gives it another one.</summary>
    private volatile string[] _addresses = [];

    /// <summary>Ends the wait before the next attempt.</summary>
    private volatile TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Ends the current connection.</summary>
    private CancellationTokenSource? _ending;

    /// <summary>When the last connection was lost.</summary>
    private long _lostAt;

    /// <summary>How long the node has to be away before the next search.</summary>
    private TimeSpan _searchAfter = FirstSearch;

    /// <summary>The loop that keeps the link alive.</summary>
    private Task _loop = Task.CompletedTask;

    /// <summary>Gets the state of the link.</summary>
    public IObservable<LinkStatus> Link => _link;

    /// <summary>Gets the address that worked last, or an empty string.</summary>
    public string Host { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the last connection used the relay.</summary>
    public bool Relayed { get; private set; }

    /// <summary>Gets the node's identity once it is known.</summary>
    public IObservable<NodeIdentity?> Identity => _identity;

    /// <summary>Gets the node's load.</summary>
    public IObservable<NodeStatus> Status => _status;

    /// <summary>Gets the limits in force on the node.</summary>
    public IObservable<NodeLimits?> Limits => _limits;

    /// <summary>Gets the agents the node publishes.</summary>
    public IObservable<AgentInstallation[]> Catalog => _catalog;

    /// <summary>Gets the agents the node has published last. They are here before the answer to a call that came after them.</summary>
    public AgentInstallation[] Agents => _catalog.Value;

    /// <summary>Gets the operating system and architecture of the node, or an empty string before the first connection.</summary>
    public string Platform => _identity.Value?.Platform ?? string.Empty;

    /// <summary>Gets whether this paired Node runs in a cloud environment.</summary>
    public bool IsCloudHost => _identity.Value?.Cloud.Length > 0;

    /// <summary>Gets how far the update of the node is.</summary>
    public IObservable<UpdateStatus> Update => _update;

    /// <summary>Gets the scheduled tasks that the host starts for this master, or <see langword="null"/> after each connection until it has told them.</summary>
    public IObservable<ScheduledTask[]?> Agenda => _agenda;

    /// <summary>Gets a value indicating whether the host starts scheduled and queued tasks by itself.</summary>
    public bool KeepsAgenda => _keepsAgenda;

    /// <summary>Gets a value indicating whether the host is an older one that leaves this to its master.</summary>
    public bool LacksAgenda => _lacksAgenda;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        _calls.Abandon();
        _stop.Dispose();
        _link.Dispose();
        _identity.Dispose();
        _status.Dispose();
        _limits.Dispose();
        _catalog.Dispose();
        _update.Dispose();
        _agenda.Dispose();
    }

    /// <summary>Starts connecting.</summary>
    internal void Start() => _loop = Task.Run(RunAsync);

    /// <summary>Uses other addresses from the next attempt on. A connection that is open stays open.</summary>
    /// <param name="next">How to reach the same node.</param>
    internal void Move(NodeEndpoint next)
    {
        _endpoint = next;
        _ = _wake.TrySetResult();
    }

    /// <summary>Connects again, so that a change of the addresses counts at once. The runs go on, and calls are answered over the next connection.</summary>
    internal void Reconnect()
    {
        lock (_endingGate)
        {
            _ = _ending?.CancelAsync();
        }
    }

    /// <summary>Starts a run.</summary>
    /// <param name="request">The request.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool StartRun(RunRequest request) => _outbox.Send(MessageKind.StartRun, request, WireCodec.WriteRequest, canWait: false);

    /// <summary>Stops a run, now or as soon as the node can be reached.</summary>
    /// <param name="runId">The run.</param>
    internal void CancelRun(Guid runId) => _ = _outbox.Send(MessageKind.CancelRun, runId, static (buffer, id) => buffer.WriteGuid(id), canWait: true);

    /// <summary>Requests a pause or resume, including after a temporary loss of connection.</summary>
    /// <param name="runId">The task or worker run.</param>
    /// <param name="paused">Whether to hold work.</param>
    internal void SetPaused(Guid runId, bool paused) =>
        _ = _outbox.Send(paused ? MessageKind.PauseRun : MessageKind.ResumeRun, runId, static (buffer, id) => buffer.WriteGuid(id), canWait: true);

    /// <summary>Removes a finished run from the node.</summary>
    /// <param name="runId">The run.</param>
    internal void ForgetRun(Guid runId) => _ = _outbox.Send(MessageKind.ForgetRun, runId, static (buffer, id) => buffer.WriteGuid(id), canWait: true);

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

    /// <summary>Answers a question, now or as soon as the node can be reached.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="approvalId">The number of the question.</param>
    /// <param name="answer">The answer.</param>
    internal void ResolveApproval(Guid runId, int approvalId, RunAnswer answer) => _ = _outbox.Send(
        MessageKind.ResolveApproval,
        (runId, approvalId, answer),
        static (buffer, state) =>
        {
            buffer.WriteGuid(state.runId);
            buffer.WriteCount(state.approvalId);
            buffer.WriteBoolean(state.answer.IsAllowed);
            WireCodec.WriteStrings(buffer, state.answer.Texts);
        },
        canWait: true);

    /// <summary>Sends something that the user writes while a task works. It travels as an answer without a question, which older nodes ignore.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="text">The message.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Tell(Guid taskId, string text)
    {
        if (DraftSecrets.Contains(text))
        {
            return;
        }

        ResolveApproval(taskId, 0, new(IsAllowed: true, [text]));
    }

    /// <summary>Sends a steering message with files already uploaded to the grid.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="text">The message.</param>
    /// <param name="files">The files.</param>
    internal void Tell(Guid taskId, string text, Attachment[] files) => _ = !DraftSecrets.Contains(text) && _outbox.Send(
        MessageKind.ResolveApproval,
        (taskId, text, files),
        static (buffer, state) =>
        {
            buffer.WriteGuid(state.taskId);
            buffer.WriteCount(0);
            buffer.WriteBoolean(true);
            WireCodec.WriteStrings(buffer, [state.text]);
            WireCodec.WriteAttachments(buffer, state.files);
        },
        canWait: true);

    /// <summary>Changes the node's limits, which the node combines with its own.</summary>
    /// <param name="limits">The limits.</param>
    internal void SetLimits(NodeLimits limits) => _ = _outbox.Send(MessageKind.SetLimits, limits, WireCodec.WriteLimits, canWait: true);

    /// <summary>Gives the host the tasks it starts at set times. They replace the ones from before.</summary>
    /// <param name="agenda">The tasks.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SetAgenda(Agenda agenda) => TrySend(
        MessageKind.SetAgenda,
        JsonSerializer.SerializeToUtf8Bytes(agenda, ControlJsonContext.Default.Agenda),
        static (buffer, bytes) => buffer.WriteRaw(bytes));

    /// <summary>Tells the host what comes after a task. This waits while the host cannot be reached.</summary>
    /// <param name="queue">The queue, which replaces the one from before.</param>
    internal void SetQueue(TaskQueue queue) => _ = !Array.Exists(queue.Tasks, static task => DraftSecrets.Contains(task.Prompt)) && _outbox.Send(
        MessageKind.SetQueue,
        JsonSerializer.SerializeToUtf8Bytes(queue, ControlJsonContext.Default.TaskQueue),
        static (buffer, bytes) => buffer.WriteRaw(bytes),
        canWait: true);

    /// <summary>Replaces a paused task's budget after explicit review and requests a resume.</summary>
    /// <param name="change">The reviewed policy.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SetTaskBudget(TaskBudgetChange change) => _outbox.Send(
        MessageKind.SetTaskBudget,
        JsonSerializer.SerializeToUtf8Bytes(change, ControlJsonContext.Default.TaskBudgetChange),
        static (buffer, bytes) => buffer.WriteRaw(bytes),
        canWait: false);

    /// <summary>Asks the host to lead a task.</summary>
    /// <param name="request">The task.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool StartTask(TaskRequest request) => !DraftSecrets.Contains(request.Prompt) && _outbox.Send(
        MessageKind.StartTask,
        JsonSerializer.SerializeToUtf8Bytes(request, ControlJsonContext.Default.TaskRequest),
        static (buffer, bytes) => buffer.WriteRaw(bytes),
        canWait: false);

    /// <summary>Tells the host about the other hosts.</summary>
    /// <param name="members">The other hosts.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SetGrid(GridMember[] members) => TrySend(
        MessageKind.SetGrid,
        JsonSerializer.SerializeToUtf8Bytes(members, ControlJsonContext.Default.GridMemberArray),
        static (buffer, bytes) => buffer.WriteRaw(bytes));

    /// <summary>Gives the host the state of a task.</summary>
    /// <param name="checkpoint">The encoded state.</param>
    /// <returns>Whether the host is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool SendCheckpoint(ReadOnlyMemory<byte> checkpoint) => TrySend(MessageKind.Checkpoint, checkpoint, static (buffer, bytes) => buffer.WriteRaw(bytes.Span));

    /// <summary>Asks the node to look for agents again.</summary>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool RefreshCatalog() => TrySend(MessageKind.RefreshCatalog, 0, static (_, _) => { });

    /// <summary>Tells the node that the account of an agent has usage again, because the user topped it up.</summary>
    /// <param name="installationId">The agent.</param>
    /// <returns>Whether the node is connected.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool UseAgain(string installationId) => TrySend(MessageKind.RefreshCatalog, installationId, static (buffer, id) => buffer.WriteString(id));

    /// <summary>Asks the host for something. The question outlives a short loss of the connection.</summary>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="call">What to ask for.</param>
    /// <param name="state">The state for the writer.</param>
    /// <param name="write">Writes the question.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The reply.</returns>
    /// <exception cref="IOException">The host is not connected, was lost or reported a problem.</exception>
    internal async Task<byte[]> CallAsync<TState>(HostCall call, TState state, Action<FrameBuffer, TState> write, CancellationToken cancellationToken)
    {
        var reply = _calls.Send(call, state, write, out var id);
        try
        {
            return await reply.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _calls.Remove(id);
        }
    }

    /// <summary>Shows the host that this side is still there.</summary>
    /// <param name="sender">The sender of the connection.</param>
    /// <param name="cancellationToken">Ends with the connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private static async Task BeatAsync(FrameSender sender, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ProtocolLimits.Heartbeat);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            sender.Send(MessageKind.Ping);
        }
    }

    /// <summary>Shows that a connection is being made, unless the host refused the last one. Why the last one failed stays visible.</summary>
    private void AnnounceAttempt()
    {
        if (_link.Value.State != LinkState.Refused)
        {
            _link.Value = new(LinkState.Connecting, _link.Value.Reason);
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
        _lostAt = timeProvider.GetTimestamp();
        while (!_stop.IsCancellationRequested)
        {
            var reason = string.Empty;
            try
            {
                AnnounceAttempt();
                await using var link = await NodeConnector.ConnectAsync(_endpoint.With(_addresses), _id, _stop.Token).ConfigureAwait(false);
                delay = 1;
                await ServeAsync(link).ConfigureAwait(false);
            }
            catch (AuthenticationException exception)
            {
                // The host may learn about this caller later, so a refusal is not final.
                _link.Value = new(LinkState.Refused, exception.Message);
                _calls.Abandon();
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
            if (timeProvider.GetElapsedTime(_lostAt) > CallPatience)
            {
                _calls.Abandon();
            }

            delay = await FollowAsync().ConfigureAwait(false) ? 1 : await WaitAsync(delay).ConfigureAwait(false);
        }
    }

    /// <summary>Looks for the node in the local network when it has been away for a while.</summary>
    /// <returns>Whether it has another address now.</returns>
    private async Task<bool> FollowAsync()
    {
        var away = timeProvider.GetElapsedTime(_lostAt);
        if (search is null || away < _searchAfter)
        {
            return false;
        }

        _searchAfter = away + TimeSpan.FromTicks(Math.Min(_searchAfter.Ticks * SearchGrowth, LastSearch.Ticks));
        var known = _endpoint.With(_addresses);
        try
        {
            var address = await search.FindAsync(known, _stop.Token).ConfigureAwait(false);
            if (address.Length == 0 || known.Hosts.Contains(address))
            {
                return false;
            }

            _endpoint = _endpoint with { Hosts = [address, .. _endpoint.Hosts] };
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Remembers what ends the current connection.</summary>
    /// <param name="ending">What ends it, or <see langword="null"/> when there is none.</param>
    private void SetEnding(CancellationTokenSource? ending)
    {
        lock (_endingGate)
        {
            _ending = ending;
        }
    }

    /// <summary>Waits before the next attempt.</summary>
    /// <param name="seconds">The number of seconds.</param>
    /// <returns>The number of seconds to wait next time.</returns>
    private async Task<int> WaitAsync(int seconds)
    {
        // A new address that arrived in the meantime is tried at once.
        _ = await Task.WhenAny(Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, _stop.Token), _wake.Task).ConfigureAwait(false);
        if (_wake.Task.IsCompleted)
        {
            _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return Math.Min(seconds * DelayGrowth, MaxDelaySeconds);
    }

    /// <summary>Reads and writes until the connection breaks.</summary>
    /// <param name="link">The open connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServeAsync(OpenLink link)
    {
        await using var stopping = _stop.Token.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), link.Ending);
        var token = link.Ending.Token;
        var sending = link.Sender.RunAsync(token);
        var beating = BeatAsync(link.Sender, token);
        try
        {
            // An older node understands nothing but its update, so the commands that wait stay here.
            var isOutdated = link.Acceptance.Protocol < ProtocolLimits.Version;
            _sender = isOutdated ? null : link.Sender;
            Host = link.Host;
            Relayed = link.Relayed;
            _searchAfter = FirstSearch;
            SetEnding(link.Ending);
            _addresses = link.Acceptance.Node.Addresses;
            _identity.Value = link.Acceptance.Node;
            _update.Value = UpdateStatus.None;
            (_agenda.Value, _lacksAgenda) = (null, false);
            if (!isOutdated)
            {
                _outbox.Open(link.Sender);
            }

            _calls.Open(link.Sender);
            _link.Value = new(isOutdated ? LinkState.Outdated : LinkState.Online, string.Empty);
            link.Reader.Watch = link.Ending;
            link.Ending.CancelAfter(ProtocolLimits.SilenceLimit);
            while (await link.Reader.ReadAsync(token).ConfigureAwait(false))
            {
                // The other messages of an older node may have another form.
                if (!isOutdated || link.Reader.Kind is MessageKind.Update or MessageKind.Reply)
                {
                    Dispatch(link.Reader.Kind, link.Reader.Payload);
                }
            }
        }
        finally
        {
            SetEnding(null);
            _sender = null;
            _outbox.Close();
            _calls.Close();
            _lostAt = timeProvider.GetTimestamp();
            await link.Ending.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await beating.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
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

            case MessageKind.Addresses:
                {
                    _addresses = WireCodec.ReadAddresses(payload);
                    _identity.Value = _identity.Value! with { Addresses = _addresses };
                    break;
                }

            case MessageKind.Update:
                {
                    OnUpdate(WireCodec.ReadUpdate(payload));
                    break;
                }

            case MessageKind.Confirmed:
                {
                    _outbox.Confirm(new WireReader(payload).ReadVarint());
                    break;
                }

            case MessageKind.Reply:
                {
                    _calls.Complete(payload);
                    break;
                }

            case MessageKind.Agenda:
                {
                    _keepsAgenda = true;
                    _agenda.Value = JsonSerializer.Deserialize(payload, ControlJsonContext.Default.ScheduledTaskArray) ?? [];
                    break;
                }

            case MessageKind.Runs:
                {
                    // A host that starts tasks by itself says so first.
                    _lacksAgenda = _agenda.Value is null;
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

    /// <summary>Takes how far the update of the host is.</summary>
    /// <param name="status">The state.</param>
    private void OnUpdate(UpdateStatus status)
    {
        // The host may repeat this. That is no news, and must not hide what a master shows about its own part of the update.
        if (_update.Value is not { } known || status with { Missing = known.Missing } != known)
        {
            _update.Value = status;
        }
    }
}
