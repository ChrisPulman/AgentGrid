// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Runs;

/// <summary>Tracks one agent turn on this host.</summary>
/// <param name="request">The request that started the run.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class RunExecution(RunRequest request, TimeProvider timeProvider) : IRunSink, IDisposable
{
    /// <summary>The private response timeout in seconds.</summary>
    private const int MemoryTimeoutSeconds = 30;

    /// <summary>Stops the agent.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Transient private calls waiting for a leader answer.</summary>
    private readonly ConcurrentDictionary<int, TaskCompletionSource<RunAnswer>> _memoryQuestions = new();

    /// <summary>Guards the authenticated private channel.</summary>
    private readonly Lock _memoryGate = new();

    /// <summary>The original authenticated owner's credential hash, held only in memory.</summary>
    private string? _memoryOwner;

    /// <summary>The owner's current connection.</summary>
    private FrameSender? _memorySender;

    /// <summary>The private call identifier, never reused in this execution.</summary>
    private int _memoryNumber = int.MaxValue;

    /// <summary>Stops the current local attempt without ending the run.</summary>
    private CancellationTokenSource _attempt = new();

    /// <summary>When the agent started, as a timestamp.</summary>
    private long _startedAt;

    /// <summary>When the agent last reported something, as a timestamp.</summary>
    private long _heardAt;

    /// <summary>When the agent asked for an approval or ended, as a timestamp.</summary>
    private long _restedAt;

    /// <summary>Gets the owner controls verified for this local admission.</summary>
    public IReadOnlyList<string> DeniedTools { get; internal set; } = [];

    /// <inheritdoc/>
    public NativeChildControls? Controls { get => Volatile.Read(ref field); set => Volatile.Write(ref field, value); }

    /// <summary>Gets the local node that actually owns the process.</summary>
    public Guid HostId { get; init; }

    /// <summary>Gets the request that started the run.</summary>
    public RunRequest Request => request;

    /// <summary>Gets a value indicating whether it works for the user who sits at this host.</summary>
    public bool IsOwn => request.MasterHostId != Guid.Empty;

    /// <summary>Gets the recorded events.</summary>
    public RunLog Log { get; } = new(request.RunId);

    /// <summary>Gets the token that stops the agent.</summary>
    public CancellationToken Stopping => _attempt.Token;

    /// <summary>Gets how the run ends when it is stopped.</summary>
    public PhaseChange StopReason { get; private set; } = new(RunPhase.Cancelled);

    /// <summary>Gets how long the agent has worked.</summary>
    public TimeSpan Elapsed => timeProvider.GetElapsedTime(_startedAt);

    /// <summary>Gets how long the agent has been waiting for an answer, or has been done.</summary>
    public TimeSpan Rest => timeProvider.GetElapsedTime(_restedAt);

    /// <summary>Gets which MCP servers work.</summary>
    public Dictionary<string, bool> Servers { get; } = [];

    /// <summary>Gets whether the run has been permanently stopped.</summary>
    internal bool IsStopped => _stop.IsCancellationRequested;

    /// <summary>Gets the authenticated local pairing for device consent, if unambiguous.</summary>
    internal string? DeviceOwner { get; init; }

    /// <summary>Gets the authenticated identity that submitted the run.</summary>
    internal string? ToolOwner { get; init; }

    /// <summary>Gets or sets whether the user wants this run suspended.</summary>
    internal bool PauseRequested { get; set; }

    /// <summary>Gets whether this attempt was interrupted for suspension.</summary>
    internal bool WasInterrupted { get; private set; }

    /// <summary>Gets or sets whether the driver owns an external job that must finish.</summary>
    internal bool IsCloud { get; set; }

    /// <summary>Gets or sets the prepared request retained across attempts.</summary>
    internal RunRequest? PreparedRequest { get; set; }

    /// <summary>Gets or sets a completed external job waiting for resume.</summary>
    internal PhaseChange? DeferredCompletion { get; set; }

    /// <summary>Gets the latest conversation identifier.</summary>
    internal string SessionId { get; private set; } = request.SessionId;

    /// <summary>Gets or sets the current attempt's conversation reservation callback.</summary>
    internal Func<string, bool>? SessionClaim { get; set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Started()
    {
        if (!PauseRequested)
        {
            Log.SetPhase(0, new(RunPhase.Running));
        }
    }

    /// <inheritdoc/>
    public void Text(OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        _heardAt = timeProvider.GetTimestamp();
        Log.Text(0, channel, utf8);
    }

    /// <inheritdoc/>
    public void Activity(RunActivity activity)
    {
        _heardAt = timeProvider.GetTimestamp();
        if (activity.Child is { ControlId: var id } child && id != Guid.Empty)
        {
            activity = activity with { Child = child with { HostId = HostId, RunId = request.RunId } };
        }

        Log.Activity(0, activity);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Working() => _heardAt = timeProvider.GetTimestamp();

    /// <inheritdoc/>
    public void Session(string sessionId)
    {
        if (SessionClaim is { } claim && !claim(sessionId))
        {
            Stop(new(RunPhase.Failed, RunFailure.Refused, "The agent reported a conversation already active in another local process."));
            throw new InvalidOperationException(StopReason.Message);
        }

        SessionId = sessionId;
        Log.Session(0, sessionId);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Usage(RunUsage usage) => Log.Usage(0, usage);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Server(string name, bool isAvailable) => Servers[name] = isAvailable;

    /// <inheritdoc/>
    public async Task<bool> ApproveAsync(RunActivity activity, CancellationToken cancellationToken) =>
        (await AskAsync(new(activity, []), cancellationToken).ConfigureAwait(false)).IsAllowed;

    /// <inheritdoc/>
    public Task<RunAnswer> AskAsync(RunQuestion question, CancellationToken cancellationToken)
    {
        _restedAt = timeProvider.GetTimestamp();
        return Log.AskAsync(0, question, out _).WaitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _ = _attempt.CancelAsync();
        Log.Dispose();
        _attempt.Dispose();
        _stop.Dispose();
    }

    /// <summary>Restores the private channel only for the original authenticated credential.</summary>
    /// <param name="owner">The authenticated credential hash.</param>
    /// <param name="sender">The authenticated connection.</param>
    internal void AttachMemory(string owner, FrameSender sender)
    {
        lock (_memoryGate)
        {
            _memoryOwner ??= owner;
            if (_memoryOwner == owner)
            {
                _memorySender = sender;
            }
        }
    }

    /// <summary>Accepts private answers only from the submitting connection.</summary>
    /// <param name="owner">The authenticated credential hash.</param>
    /// <param name="sender">The answering connection.</param>
    /// <param name="number">The private request identifier.</param>
    /// <param name="answer">The private response.</param>
    /// <returns>Whether the identifier belongs to the private channel.</returns>
    internal bool ResolveMemory(string owner, FrameSender sender, int number, RunAnswer answer)
    {
        if (number < (1 << 30))
        {
            return false;
        }

        lock (_memoryGate)
        {
            if (_memoryOwner == owner && ReferenceEquals(_memorySender, sender) && _memoryQuestions.TryRemove(number, out var pending))
            {
                _ = pending.TrySetResult(answer);
            }
        }

        return true;
    }

    /// <summary>Calls the leader's memory over this run's private, transient channel.</summary>
    /// <param name="operation">The memory operation.</param>
    /// <param name="text">The private input.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The private response.</returns>
    /// <exception cref="InvalidOperationException">The channel is unavailable, exhausted, or declined.</exception>
    internal async Task<string> MemoryCallAsync(string operation, string text, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Stopping);
        deadline.CancelAfter(TimeSpan.FromSeconds(MemoryTimeoutSeconds));
        var pending = new TaskCompletionSource<RunAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var number = Interlocked.Decrement(ref _memoryNumber);
        if (number < (1 << 30))
        {
            throw new InvalidOperationException("Memory request identifiers exhausted.");
        }

        _memoryQuestions[number] = pending;
        try
        {
            lock (_memoryGate)
            {
                if (_memorySender is null)
                {
                    throw new InvalidOperationException("Memory leader is unavailable.");
                }

                _memorySender.Send(MessageKind.RunApproval, (request.RunId, number, operation, text), static (buffer, state) =>
                {
                    buffer.WriteGuid(state.RunId);
                    buffer.WriteCount(0);
                    buffer.WriteCount(0);
                    buffer.WriteCount(state.number);
                    buffer.WriteString(string.Empty);
                    buffer.WriteString(string.Empty);
                    WireCodec.WriteQuestions(buffer, []);
                    buffer.WriteString(state.operation);
                    buffer.WriteString(state.text);
                });
            }

            var answer = await pending.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
            return answer.IsAllowed ? answer.GetText(0) : throw new InvalidOperationException("Memory request declined.");
        }
        finally
        {
            _ = _memoryQuestions.TryRemove(number, out _);
        }
    }

    /// <summary>Notes that the agent starts now.</summary>
    internal void Begin()
    {
        _attempt.Dispose();
        _attempt = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        WasInterrupted = false;
        _startedAt = timeProvider.GetTimestamp();
        _heardAt = _startedAt;
        Log.SetPhase(0, new(RunPhase.Starting));
    }

    /// <summary>Notes that the agent has ended.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void End() => _restedAt = timeProvider.GetTimestamp();

    /// <summary>Stops the agent.</summary>
    /// <param name="reason">How the run ends.</param>
    internal void Stop(PhaseChange reason)
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        StopReason = reason;
        _ = _stop.CancelAsync();
        _ = _attempt.CancelAsync();
    }

    /// <summary>Interrupts a local attempt and keeps its work for continuation.</summary>
    internal void Interrupt()
    {
        if (IsCloud || IsStopped)
        {
            return;
        }

        WasInterrupted = true;
        _ = _attempt.CancelAsync();
    }

    /// <summary>Tells the followers that the agent is still at work.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReportProgress() => Log.Report(0, new((int)Elapsed.TotalSeconds, (int)timeProvider.GetElapsedTime(_heardAt).TotalSeconds));
}
