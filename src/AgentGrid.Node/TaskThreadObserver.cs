// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>Retains bounded public history while replaying the complete host stream.</summary>
internal sealed class TaskThreadObserver : IRunObserver
{
    /// <summary>The retained event limit.</summary>
    private const int EventLimit = 128;

    /// <summary>The public answer limit.</summary>
    private const int AnswerLimit = 65_536;

    /// <summary>The retained question limit.</summary>
    private const int PendingLimit = 64;

    /// <summary>The selected thread.</summary>
    private readonly RunSummary _run;

    /// <summary>The newest public events.</summary>
    private readonly Queue<TaskThreadEvent> _history = new();

    /// <summary>The unanswered question summaries.</summary>
    private readonly Dictionary<int, TaskThreadPending> _pending = [];

    /// <summary>The bounded answer.</summary>
    private readonly StringBuilder _answer = new();

    /// <summary>The most recent sequence.</summary>
    private uint _sequence;

    /// <summary>The current run phase.</summary>
    private RunPhase _phase;

    /// <summary>Whether any retained output was shortened.</summary>
    private bool _truncated;

    /// <summary>Initializes a new instance of the <see cref="TaskThreadObserver"/> class.</summary>
    /// <param name="run">The selected authenticated summary.</param>
    internal TaskThreadObserver(RunSummary run)
    {
        _run = run;
        _phase = run.Phase;
        _truncated = run.Prompt.Length > TaskThreadItem.TextLimit || run.Leader.Length > TaskThreadItem.TextLimit;
    }

    /// <summary>Gets whether the snapshot has pending human input.</summary>
    internal bool NeedsHuman => _phase == RunPhase.AwaitingApproval || _pending.Count > 0;

    /// <inheritdoc/>
    public void OnRuns(RunSummary[] runs)
    {
        var run = Array.Find(runs, item => item.RunId == _run.RunId);
        if (run is not null)
        {
            _phase = run.Phase;
        }
    }

    /// <inheritdoc/>
    public bool Accept(Guid runId, uint sequence)
    {
        if (runId != _run.RunId || sequence <= _sequence)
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
        }

        Add(lane, "phase", change.Phase.ToString());
    }

    /// <inheritdoc/>
    public void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        if (channel != OutputChannel.Answer)
        {
            return;
        }

        var text = Encoding.UTF8.GetString(utf8);
        var remaining = AnswerLimit - _answer.Length;
        _ = _answer.Append(text.AsSpan(0, Math.Min(remaining, text.Length)));
        _truncated |= text.Length > remaining;
        Add(lane, "answer", text);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnLane(LaneKey lane, LaneInfo info) => Add(lane, "lane", info.Title);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnActivity(LaneKey lane, RunActivity activity) => Add(lane, "activity", $"{activity.Title}\n{activity.Detail}");

    /// <inheritdoc/>
    public void OnApproval(LaneKey lane, int approvalId, RunQuestion question)
    {
        if (_pending.Count < PendingLimit || _pending.ContainsKey(approvalId))
        {
            _pending[approvalId] = new(approvalId, lane.Lane, Clip(question.Activity.Title), Clip(question.Activity.Detail));
        }
        else
        {
            _truncated = true;
        }

        Add(lane, "question", question.Activity.Title);
    }

    /// <inheritdoc/>
    public void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer)
    {
        _ = _pending.Remove(approvalId);
        Add(lane, "questionResolved", string.Empty);
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void OnSession(LaneKey lane, string sessionId) => Add(lane, "session", sessionId);

    /// <inheritdoc/>
    public void OnUsage(LaneKey lane, RunUsage usage) { }

    /// <inheritdoc/>
    public void OnProgress(LaneKey lane, RunProgress progress) { }

    /// <summary>Builds the bounded response after the host's replay barrier.</summary>
    /// <returns>The retained state.</returns>
    internal TaskThreadReply Snapshot() => new("thread", [TaskThreadItem.From(_run with { Phase = _phase })])
    {
        Sequence = _sequence,
        Truncated = _truncated,
        Answer = _answer.ToString(),
        History = [.. _history],
        Pending = [.. _pending.Values],
    };

    /// <summary>Bounds a field while remembering omitted output.</summary>
    /// <param name="text">The public field.</param>
    /// <returns>The bounded field.</returns>
    private string Clip(string text)
    {
        _truncated |= text.Length > TaskThreadItem.TextLimit;
        return TaskThreadItem.Clip(text);
    }

    /// <summary>Retains the newest bounded events.</summary>
    /// <param name="lane">The source lane.</param>
    /// <param name="type">The public event type.</param>
    /// <param name="text">The public text.</param>
    private void Add(LaneKey lane, string type, string text)
    {
        if (_history.Count == EventLimit)
        {
            _ = _history.Dequeue();
            _truncated = true;
        }

        _history.Enqueue(new(_sequence, lane.Lane, type, Clip(text)));
    }
}
