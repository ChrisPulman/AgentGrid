// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests.Fakes;

/// <summary>Records everything a link reports.</summary>
internal sealed class RecordingObserver : IRunObserver
{
    /// <summary>The highest event of each run.</summary>
    private readonly ConcurrentDictionary<Guid, uint> _sequences = [];

    /// <summary>The text of each lane.</summary>
    private readonly ConcurrentDictionary<LaneKey, string> _texts = [];

    /// <summary>The phase of each lane.</summary>
    private readonly ConcurrentDictionary<LaneKey, PhaseChange> _phases = [];

    /// <summary>The sub-tasks.</summary>
    private readonly ConcurrentDictionary<LaneKey, LaneInfo> _lanes = [];

    /// <summary>The number of the last approval.</summary>
    private volatile int _approval;

    /// <summary>The number of approvals.</summary>
    private volatile int _approvals;

    /// <summary>Gets the number of the last approval, or zero.</summary>
    public int Approval => _approval;

    /// <summary>Gets the number of approvals so far.</summary>
    public int Approvals => _approvals;

    /// <summary>Gets the last question of an agent.</summary>
    public RunQuestion? Question { get; private set; }

    /// <summary>Gets the last conversation.</summary>
    public string Session { get; private set; } = string.Empty;

    /// <summary>Gets the last usage.</summary>
    public RunUsage Usage { get; private set; }

    /// <summary>Gets the runs the host listed last.</summary>
    public RunSummary[] Listed { get; private set; } = [];

    /// <summary>Gets the first run list even if later updates arrive before the test reads it.</summary>
    public RunSummary[]? FirstList { get; private set; }

    /// <inheritdoc/>
    public void OnRuns(RunSummary[] runs)
    {
        FirstList ??= runs;
        Listed = runs;
    }

    /// <inheritdoc/>
    public bool Accept(Guid runId, uint sequence)
    {
        if (sequence <= _sequences.GetValueOrDefault(runId))
        {
            return false;
        }

        _sequences[runId] = sequence;
        return true;
    }

    /// <inheritdoc/>
    public void OnLane(LaneKey lane, LaneInfo info) => _lanes[lane] = info;

    /// <inheritdoc/>
    public void OnPhase(LaneKey lane, PhaseChange change) => _phases[lane] = change;

    /// <inheritdoc/>
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8) =>
        _texts[lane] = _texts.GetValueOrDefault(lane) + Encoding.UTF8.GetString(utf8);

    /// <inheritdoc/>
    public void OnActivity(LaneKey lane, RunActivity activity) => _texts[lane] = $"{_texts.GetValueOrDefault(lane)}[{activity.Title}]";

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question)
    {
        Question = question;
        _ = Interlocked.Increment(ref _approvals);
        _approval = approvalId;
    }

    /// <inheritdoc/>
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer) => _approval = 0;

    /// <inheritdoc/>
    public void OnSession(LaneKey lane, string sessionId) => Session = sessionId;

    /// <inheritdoc/>
    public void OnUsage(LaneKey lane, RunUsage usage) => Usage = usage;

    /// <inheritdoc/>
    public void OnProgress(LaneKey lane, RunProgress progress)
    {
        // Tests do not look at the regular reports.
    }

    /// <summary>Gets the phase of a lane.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="lane">The lane.</param>
    /// <returns>The phase, or <see langword="null"/> before the first event.</returns>
    internal RunPhase? GetPhase(Guid runId, int lane = 0) => _phases.TryGetValue(new(runId, lane), out var change) ? change.Phase : null;

    /// <summary>Gets why a lane failed.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="lane">The lane.</param>
    /// <returns>The reason.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal RunFailure GetFailure(Guid runId, int lane = 0) => _phases.GetValueOrDefault(new(runId, lane)).Failure;

    /// <summary>Gets the text of a lane.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="lane">The lane.</param>
    /// <returns>The text.</returns>
    internal string GetText(Guid runId, int lane = 0) => _texts.GetValueOrDefault(new(runId, lane)) ?? string.Empty;

    /// <summary>Gets a sub-task.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="lane">The lane.</param>
    /// <returns>The sub-task, or <see langword="null"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal LaneInfo? GetLane(Guid runId, int lane) => _lanes.GetValueOrDefault(new(runId, lane));

    /// <summary>Gets why a run has its phase.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>The explanation.</returns>
    internal string GetMessage(Guid runId) => _phases.GetValueOrDefault(new(runId, 0)).Message ?? string.Empty;
}
