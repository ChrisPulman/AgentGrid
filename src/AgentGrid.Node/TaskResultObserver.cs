// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>Retains only the main lane answer with a fixed UTF-8 size bound.</summary>
/// <param name="id">The selected task.</param>
internal sealed class TaskResultObserver(Guid id) : IRunObserver
{
    /// <summary>The maximum retained answer size.</summary>
    internal const int MaximumBytes = 1_048_576;

    /// <summary>Answer bytes preserve characters split across frames.</summary>
    private readonly ArrayBufferWriter<byte> _answer = new();

    /// <summary>The accepted event sequence.</summary>
    private uint _sequence;

    /// <summary>Whether the answer exceeded the bound.</summary>
    private bool _oversized;

    /// <summary>Gets whether the initial list contains the task.</summary>
    internal bool Found { get; private set; }

    /// <summary>Gets the phase of the main lane.</summary>
    internal RunPhase Phase { get; private set; }

    /// <summary>Gets the answer bytes or an invalid empty answer after overflow.</summary>
    internal ReadOnlyMemory<byte> Answer => _oversized ? ReadOnlyMemory<byte>.Empty : _answer.WrittenMemory;

    /// <inheritdoc/>
    public void OnRuns(RunSummary[] runs)
    {
        var run = Array.Find(runs, run => run.RunId == id);
        Found = run is not null;
        if (run is not null)
        {
            Phase = run.Phase;
        }
    }

    /// <inheritdoc/>
    public bool Accept(Guid runId, uint sequence)
    {
        if (runId != id || sequence <= _sequence)
        {
            return false;
        }

        _sequence = sequence;
        return true;
    }

    /// <inheritdoc/>
    public void OnPhase(LaneKey lane, PhaseChange change)
    {
        if (lane.Lane == 0)
        {
            Phase = change.Phase;
        }
    }

    /// <inheritdoc/>
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        if (lane.Lane != 0 || channel != OutputChannel.Answer || _oversized)
        {
            return;
        }

        if (utf8.Length > MaximumBytes - _answer.WrittenCount)
        {
            _oversized = true;
            _answer.Clear();
            return;
        }

        _answer.Write(utf8);
    }

    /// <inheritdoc/>
    public void OnLane(LaneKey lane, LaneInfo info) { }

    /// <inheritdoc/>
    public void OnActivity(LaneKey lane, RunActivity activity) { }

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question) { }

    /// <inheritdoc/>
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer) { }

    /// <inheritdoc/>
    public void OnSession(LaneKey lane, string sessionId) { }

    /// <inheritdoc/>
    public void OnUsage(LaneKey lane, RunUsage usage) { }

    /// <inheritdoc/>
    public void OnProgress(LaneKey lane, RunProgress progress) { }
}
