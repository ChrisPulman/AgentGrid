// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Runs;

/// <summary>Tracks one agent turn on this host.</summary>
/// <param name="request">The request that started the run.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class RunExecution(RunRequest request, TimeProvider timeProvider) : IRunSink, IDisposable
{
    /// <summary>Stops the agent.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>When the agent started, as a timestamp.</summary>
    private long _startedAt;

    /// <summary>When the agent last reported something, as a timestamp.</summary>
    private long _heardAt;

    /// <summary>When the agent asked for an approval or ended, as a timestamp.</summary>
    private long _restedAt;

    /// <summary>Gets the request that started the run.</summary>
    public RunRequest Request => request;

    /// <summary>Gets a value indicating whether it works for the user who sits at this host.</summary>
    public bool IsOwn => request.MasterHostId != Guid.Empty;

    /// <summary>Gets the recorded events.</summary>
    public RunLog Log { get; } = new(request.RunId);

    /// <summary>Gets the token that stops the agent.</summary>
    public CancellationToken Stopping => _stop.Token;

    /// <summary>Gets how the run ends when it is stopped.</summary>
    public PhaseChange StopReason { get; private set; } = new(RunPhase.Cancelled);

    /// <summary>Gets how long the agent has worked.</summary>
    public TimeSpan Elapsed => timeProvider.GetElapsedTime(_startedAt);

    /// <summary>Gets how long the agent has been waiting for an answer, or has been done.</summary>
    public TimeSpan Rest => timeProvider.GetElapsedTime(_restedAt);

    /// <summary>Gets which MCP servers work.</summary>
    public Dictionary<string, bool> Servers { get; } = [];

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Started() => Log.SetPhase(0, new(RunPhase.Running));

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
        Log.Activity(0, activity);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Working() => _heardAt = timeProvider.GetTimestamp();

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Session(string sessionId) => Log.Session(0, sessionId);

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
        Log.Dispose();
        _stop.Dispose();
    }

    /// <summary>Notes that the agent starts now.</summary>
    internal void Begin()
    {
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
    }

    /// <summary>Tells the followers that the agent is still at work.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReportProgress() => Log.Report(0, new((int)Elapsed.TotalSeconds, (int)timeProvider.GetElapsedTime(_heardAt).TotalSeconds));
}
