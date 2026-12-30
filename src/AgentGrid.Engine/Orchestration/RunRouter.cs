// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Passes the events of one host to the runs they belong to.</summary>
/// <param name="onRuns">Handles the host's list of runs and tasks.</param>
/// <param name="onQuestion">Handles a question of an agent.</param>
internal sealed class RunRouter(Action<RunSummary[]> onRuns, Action<RemoteRun, int, RunQuestion> onQuestion) : IRunObserver
{
    /// <summary>The runs an orchestrator waits for.</summary>
    private readonly ConcurrentDictionary<Guid, RemoteRun> _runs = [];

    /// <summary>Gets the runs an orchestrator waits for.</summary>
    public IEnumerable<KeyValuePair<Guid, RemoteRun>> Runs => _runs;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnRuns(RunSummary[] runs) => onRuns(runs);

    /// <inheritdoc/>
    public bool Accept(Guid runId, uint sequence) => _runs.TryGetValue(runId, out var run) && run.Accept(sequence);

    /// <inheritdoc/>
    public void OnLane(LaneKey lane, LaneInfo info)
    {
        // Runs on a host have no lanes. Only tasks have, and a task is followed by masters.
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnPhase(LaneKey lane, PhaseChange change) => Find(lane)?.OnPhase(change);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8) => Find(lane)?.OnText(channel, utf8);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnActivity(LaneKey lane, RunActivity activity) => Find(lane)?.OnActivity(activity);

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question)
    {
        if (Find(lane) is { } run)
        {
            onQuestion(run, approvalId, question);
        }
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer) => Find(lane)?.OnApprovalResolved(approvalId, answer);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnSession(LaneKey lane, string sessionId) => Find(lane)?.OnSession(sessionId);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnUsage(LaneKey lane, RunUsage usage) => Find(lane)?.OnUsage(usage);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnProgress(LaneKey lane, RunProgress progress) => Find(lane)?.OnProgress(progress);

    /// <summary>Starts to listen to a run.</summary>
    /// <param name="run">The run.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Add(RemoteRun run) => _runs[run.Request.RunId] = run;

    /// <summary>Checks ownership before returning an asynchronous decision to a worker.</summary>
    /// <param name="run">The route that received the original question.</param>
    /// <returns>Whether the same attempt is still attached.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsAttached(RemoteRun run) => _runs.GetValueOrDefault(run.Request.RunId) == run;

    /// <summary>Stops listening to a run.</summary>
    /// <param name="runId">The run.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove(Guid runId) => _ = _runs.TryRemove(runId, out _);

    /// <summary>Finds a run.</summary>
    /// <param name="lane">The lane of the event.</param>
    /// <returns>The run, or <see langword="null"/> when nobody waits for it any more.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private RemoteRun? Find(LaneKey lane) => _runs.GetValueOrDefault(lane.RunId);
}
