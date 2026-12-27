// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>Builds a snapshot from retained events and emits answer and question events.</summary>
/// <param name="id">The selected task.</param>
/// <param name="events">The optional event destination.</param>
internal sealed class TaskObservation(Guid id, TextWriter? events) : IRunObserver
{
    /// <summary>The retained answer.</summary>
    private readonly StringBuilder _answer = new();

    /// <summary>The last accepted sequence.</summary>
    private uint _sequence;

    /// <summary>The current phase.</summary>
    private RunPhase _phase;

    /// <summary>The current explanation.</summary>
    private string _message = string.Empty;

    /// <summary>Gets pending approvals.</summary>
    public Dictionary<int, TaskQuestion> Questions { get; } = [];

    /// <summary>Gets whether the initial task list contains this task.</summary>
    public bool Found { get; private set; }

    /// <summary>Gets whether the turn has ended.</summary>
    public bool IsFinished => _phase is RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled;

    /// <summary>Gets the command result.</summary>
    internal int ExitCode => GetExitCode();

    /// <inheritdoc/>
    public void OnRuns(RunSummary[] runs)
    {
        var run = Array.Find(runs, run => run.RunId == id);
        Found = run is not null;
        if (run is not null)
        {
            _phase = run.Phase;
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
            _phase = change.Phase;
            _message = change.Message;
        }

        Emit(lane, "phase", change.Phase.ToString());
    }

    /// <inheritdoc/>
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        if (channel != OutputChannel.Answer)
        {
            return;
        }

        var text = Encoding.UTF8.GetString(utf8);
        _ = _answer.Append(text);
        Emit(lane, "answer", text);
    }

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question)
    {
        Questions[approvalId] = new(approvalId, lane.Lane, question);
        Emit(lane, "question", string.Empty);
    }

    /// <inheritdoc/>
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer)
    {
        _ = Questions.Remove(approvalId);
        Emit(lane, "questionResolved", string.Empty);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnLane(LaneKey lane, LaneInfo info) => Emit(lane, "lane", info.Title);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnActivity(LaneKey lane, RunActivity activity) => Emit(lane, "activity", activity.Title);

    /// <inheritdoc/>
    public void OnSession(LaneKey lane, string sessionId) { }

    /// <inheritdoc/>
    public void OnUsage(LaneKey lane, RunUsage usage) { }

    /// <inheritdoc/>
    public void OnProgress(LaneKey lane, RunProgress progress) { }

    /// <summary>Builds the current JSON result.</summary>
    /// <returns>The current response.</returns>
    internal TaskReply Snapshot() => new(id, "status", _message) { Phase = _phase.ToString(), Answer = _answer.ToString(), Questions = [.. Questions.Values], Sequence = _sequence };

    /// <summary>Chooses a stable command result.</summary>
    /// <returns>The process exit code.</returns>
    private int GetExitCode()
    {
        if (_phase is RunPhase.Failed or RunPhase.Cancelled)
        {
            return 1;
        }

        return Questions.Count > 0 || _phase == RunPhase.AwaitingApproval ? TaskExit.Question : 0;
    }

    /// <summary>Writes one complete NDJSON event.</summary>
    /// <param name="lane">The event lane.</param>
    /// <param name="type">The event type.</param>
    /// <param name="text">The public event text.</param>
    private void Emit(LaneKey lane, string type, string text)
    {
        TaskReply reply = new(id, type, text) { Sequence = _sequence, Lane = lane.Lane, Questions = [.. Questions.Values] };
        events?.WriteLine(JsonSerializer.Serialize(reply, TaskJsonContext.Default.TaskReply));
    }
}
