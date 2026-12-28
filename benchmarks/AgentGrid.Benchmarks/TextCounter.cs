// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Benchmarks;

/// <summary>Counts text on both ends of the connection and ignores everything else.</summary>
internal sealed class TextCounter : IRunSink, IRunObserver
{
    /// <summary>Gets the bytes of text so far.</summary>
    public long Bytes { get; private set; }

    /// <inheritdoc/>
    public NativeChildControls? Controls { get; set; }

    /// <inheritdoc/>
    public void Started() => Bytes = 0;

    /// <inheritdoc/>
    public void Text(OutputChannel channel, ReadOnlySpan<byte> utf8) => Bytes += utf8.Length;

    /// <inheritdoc/>
    public void Activity(RunActivity activity) => Bytes++;

    /// <inheritdoc/>
    public void Working() => Bytes++;

    /// <inheritdoc/>
    public void Session(string sessionId) => Bytes++;

    /// <inheritdoc/>
    public void Usage(RunUsage usage) => Bytes++;

    /// <inheritdoc/>
    public void Server(string name, bool isAvailable) => Bytes++;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<bool> ApproveAsync(RunActivity activity, CancellationToken cancellationToken) => Task.FromResult(false);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<RunAnswer> AskAsync(RunQuestion question, CancellationToken cancellationToken) => Task.FromResult(RunAnswer.Declined);

    /// <inheritdoc/>
    public void OnRuns(RunSummary[] runs) => Bytes++;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Accept(Guid runId, uint sequence) => true;

    /// <inheritdoc/>
    public void OnLane(LaneKey lane, LaneInfo info) => Bytes++;

    /// <inheritdoc/>
    public void OnPhase(LaneKey lane, PhaseChange change) => Bytes++;

    /// <inheritdoc/>
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8) => Bytes += utf8.Length;

    /// <inheritdoc/>
    public void OnActivity(LaneKey lane, RunActivity activity) => Bytes++;

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question) => Bytes++;

    /// <inheritdoc/>
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer) => Bytes++;

    /// <inheritdoc/>
    public void OnSession(LaneKey lane, string sessionId) => Bytes++;

    /// <inheritdoc/>
    public void OnUsage(LaneKey lane, RunUsage usage) => Bytes++;

    /// <inheritdoc/>
    public void OnProgress(LaneKey lane, RunProgress progress) => Bytes++;
}
