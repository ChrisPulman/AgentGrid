// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Passes the events of one host to the inbox.</summary>
/// <param name="hostId">The host.</param>
/// <param name="inbox">The inbox.</param>
internal sealed class HostFeed(Guid hostId, Inbox inbox) : IRunObserver
{
    /// <summary>The last event of each task, so that nothing is shown twice after a reconnect.</summary>
    private readonly ConcurrentDictionary<Guid, uint> _sequences = [];

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnRuns(RunSummary[] runs) => inbox.Add(new(hostId, FeedKind.Runs, default, 0, null, runs));

    /// <inheritdoc/>
    public bool Accept(Guid runId, uint sequence)
    {
        if (sequence <= GetLast(runId))
        {
            return false;
        }

        _sequences[runId] = sequence;
        return true;
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnLane(LaneKey lane, LaneInfo info) => inbox.Add(new(hostId, FeedKind.Lane, lane, 0, null, info));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnPhase(LaneKey lane, PhaseChange change) => inbox.Add(new(hostId, FeedKind.Phase, lane, 0, null, change));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8) =>
        inbox.AddText(hostId, channel == OutputChannel.Answer ? FeedKind.Answer : FeedKind.Reasoning, lane, utf8);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnActivity(LaneKey lane, RunActivity activity) => inbox.Add(new(hostId, FeedKind.Activity, lane, 0, null, activity));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question) => inbox.Add(new(hostId, FeedKind.Approval, lane, approvalId, null, question));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer) => inbox.Add(new(hostId, FeedKind.Resolved, lane, approvalId, null, answer));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnSession(LaneKey lane, string sessionId) => inbox.Add(new(hostId, FeedKind.Session, lane, 0, null, sessionId));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnUsage(LaneKey lane, RunUsage usage) => inbox.Add(new(hostId, FeedKind.Usage, lane, 0, null, usage));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnProgress(LaneKey lane, RunProgress progress) => inbox.Add(new(hostId, FeedKind.Progress, lane, 0, null, progress));

    /// <summary>Gets the last event of a task that was shown.</summary>
    /// <param name="taskId">The task.</param>
    /// <returns>Its number, or zero.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint GetLast(Guid taskId) => _sequences.GetValueOrDefault(taskId);

    /// <summary>Forgets what was shown of a task.</summary>
    /// <param name="taskId">The task.</param>
    internal void Reset(Guid taskId) => _ = _sequences.TryRemove(taskId, out _);
}
