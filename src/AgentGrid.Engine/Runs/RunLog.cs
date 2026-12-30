// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Runs;

/// <summary>Records a run or task as encoded events, so that a follower can join late or reconnect and miss nothing.</summary>
/// <param name="runId">The run or task.</param>
/// <param name="hooks">The host owner's lifecycle recipient.</param>
internal sealed class RunLog(Guid runId, LifecycleHooks? hooks = null) : IDisposable
{
    /// <summary>The most bytes of events to remember.</summary>
    private const int MaxLog = 2 * 1024 * 1024;

    /// <summary>The bytes to remember once the limit is passed.</summary>
    private const int TrimmedLog = MaxLog / 2;

    /// <summary>The size of the run identifier that starts every event.</summary>
    private const int IdSize = 16;

    /// <summary>Guards everything below.</summary>
    private readonly Lock _gate = new();

    /// <summary>The encoded events.</summary>
    private readonly FrameBuffer _log = new();

    /// <summary>The peers that follow this run.</summary>
    private readonly List<FrameSender> _followers = [];

    /// <summary>The questions nobody has answered yet.</summary>
    private readonly Dictionary<int, (int Lane, TaskCompletionSource<RunAnswer> Answer)> _questions = [];

    /// <summary>The number of the last event.</summary>
    private uint _sequence;

    /// <summary>Gets what tells this record from the one before a restart of the host.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Gets the phase of the run itself.</summary>
    public RunPhase Phase { get; private set; }

    /// <summary>Gets negotiated transport observations for this task.</summary>
    internal MemoryModes MemoryModes { get; init; } = new();

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            _followers.Clear();
            _log.Dispose();
        }
    }

    /// <summary>Opens a lane for a sub-task.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="info">The sub-task.</param>
    internal void Open(int lane, LaneInfo info)
    {
        lock (_gate)
        {
            var start = Begin(MessageKind.RunLane, lane);
            _log.WriteString(info.Title);
            _log.WriteString(info.Node);
            _log.WriteString(info.Host);
            _log.WriteString(info.Model);
            _log.WriteString(info.Prompt);
            _log.WriteString(info.WorkerLabel);
            _log.WriteString(info.AssignmentId);
            _log.WriteGuid(info.WorkerHostId);
            _log.WriteString(info.InstallationId);
            Commit(start);
        }
    }

    /// <summary>Changes a phase. A run that has ended keeps its phase.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="change">The new phase.</param>
    internal void SetPhase(int lane, PhaseChange change)
    {
        lock (_gate)
        {
            if (Phase.IsFinished)
            {
                return;
            }

            if (change.Phase.IsFinished || change.Phase == RunPhase.Paused)
            {
                WithdrawQuestions(lane);
            }

            WritePhase(lane, change);
        }
    }

    /// <summary>Records text.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="channel">The kind of text.</param>
    /// <param name="utf8">The text.</param>
    internal void Text(int lane, OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        lock (_gate)
        {
            var start = Begin(MessageKind.RunText, lane);
            _log.WriteCount((int)channel);
            _log.WriteUtf8(utf8);
            Commit(start);
        }
    }

    /// <summary>Records a tool being used.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="activity">The activity.</param>
    internal void Activity(int lane, in RunActivity activity)
    {
        lock (_gate)
        {
            var start = Begin(MessageKind.RunActivity, lane);
            _log.WriteString(activity.Title);
            _log.WriteString(activity.Detail);
            if (activity.Child is { } child)
            {
                _log.WriteUtf8(JsonSerializer.SerializeToUtf8Bytes(child, ControlJsonContext.Default.NativeChildEvent));
            }
            else if (activity.Reply is { } reply)
            {
                // Earlier readers consume only the optional child slot.
                _log.WriteUtf8("null"u8);
                _log.WriteUtf8(JsonSerializer.SerializeToUtf8Bytes(reply, ControlJsonContext.Default.RunReply));
            }
            else if (activity.Samples is { Length: > 0 } samples)
            {
                _log.WriteUtf8("null"u8);
                _log.WriteUtf8("null"u8);
                _log.WriteUtf8(JsonSerializer.SerializeToUtf8Bytes(samples, ControlJsonContext.Default.UsageSampleArray));
            }

            Commit(start);
        }
    }

    /// <summary>Records the conversation.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="sessionId">The conversation.</param>
    internal void Session(int lane, string sessionId)
    {
        lock (_gate)
        {
            var start = Begin(MessageKind.RunSession, lane);
            _log.WriteString(sessionId);
            Commit(start);
        }
    }

    /// <summary>Records token usage.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="usage">The usage so far.</param>
    internal void Usage(int lane, in RunUsage usage)
    {
        lock (_gate)
        {
            var start = Begin(MessageKind.RunUsage, lane);
            _log.WriteInt64(usage.InputTokens);
            _log.WriteInt64(usage.OutputTokens);
            _log.WriteBoolean(usage.CachedInputTokens.HasValue);
            if (usage.CachedInputTokens is { } cached)
            {
                _log.WriteInt64(cached);
            }

            Commit(start);
        }
    }

    /// <summary>Tells the followers that the run is alive. This is not recorded.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="progress">The progress.</param>
    internal void Report(int lane, RunProgress progress)
    {
        lock (_gate)
        {
            foreach (var follower in _followers)
            {
                follower.Send(
                    MessageKind.RunProgress,
                    (runId, lane, progress),
                    static (buffer, state) =>
                    {
                        buffer.WriteGuid(state.runId);
                        buffer.WriteCount(0);
                        buffer.WriteCount(state.lane);
                        buffer.WriteCount(state.progress.ElapsedSeconds);
                        buffer.WriteCount(state.progress.SilentSeconds);
                    });
            }
        }
    }

    /// <summary>Asks the user something.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="question">What the agent wants.</param>
    /// <param name="questionId">The number that <see cref="Resolve"/> expects.</param>
    /// <returns>The answer. A question that is withdrawn counts as declined.</returns>
    internal Task<RunAnswer> AskAsync(int lane, RunQuestion question, out int questionId)
    {
        if (question.MemoryOperation.Length > 0 || question.MemoryText.Length > 0)
        {
            questionId = 0;
            return Task.FromResult(RunAnswer.Declined);
        }

        var answer = new TaskCompletionSource<RunAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Phase.IsFinished || Phase is RunPhase.Pausing or RunPhase.Paused)
            {
                questionId = 0;
                return Task.FromResult(RunAnswer.Declined);
            }

            do
            {
                // An answer that is late must not fit a question that was asked after a restart.
                questionId = RandomNumberGenerator.GetInt32(1, 1 << 30);
            }
            while (!_questions.TryAdd(questionId, (lane, answer)));

            hooks?.Publish(runId, "approval", lane, questionId);
            var start = Begin(MessageKind.RunApproval, lane);
            _log.WriteCount(questionId);
            _log.WriteString(question.Activity.Title);
            _log.WriteString(question.Activity.Detail);
            WireCodec.WriteQuestions(_log, question.Questions);
            if (question.IsClarification && question.Questions.Length > 0)
            {
                _log.WriteBoolean(true);
            }

            Commit(start);
            WritePhase(lane, new(RunPhase.AwaitingApproval));
        }

        return answer.Task;
    }

    /// <summary>Looks for questions that wait for an answer while nobody shows them.</summary>
    /// <param name="known">The numbers of the questions that were found before. New ones are added.</param>
    /// <returns>Whether there is a new one that nobody shows.</returns>
    internal bool FindQuestions(HashSet<int> known)
    {
        lock (_gate)
        {
            var isNew = false;
            foreach (var number in _questions.Keys)
            {
                isNew |= known.Add(number);
            }

            // A master that follows the run shows the question.
            return isNew && _followers.Count == 0;
        }
    }

    /// <summary>Answers a question. An unknown or answered question changes nothing.</summary>
    /// <param name="questionId">The question.</param>
    /// <param name="answer">The answer.</param>
    internal void Resolve(int questionId, RunAnswer answer)
    {
        lock (_gate)
        {
            if (!_questions.TryGetValue(questionId, out var question))
            {
                return;
            }

            Close(questionId, question.Lane, question.Answer, answer);
            if (!HasQuestions(question.Lane) && Phase is not (RunPhase.Pausing or RunPhase.Paused))
            {
                WritePhase(question.Lane, new(RunPhase.Running));
            }
        }
    }

    /// <summary>Sends the missed events to a peer and keeps it up to date.</summary>
    /// <param name="follower">The peer.</param>
    /// <param name="afterSequence">The last event the peer has.</param>
    internal void Attach(FrameSender follower, uint afterSequence)
    {
        lock (_gate)
        {
            follower.SendEncoded(_log.WrittenSpan[FindAfter(afterSequence)..]);
            if (!_followers.Contains(follower))
            {
                _followers.Add(follower);
            }
        }
    }

    /// <summary>Stops sending events to a peer.</summary>
    /// <param name="follower">The peer.</param>
    internal void Detach(FrameSender follower)
    {
        lock (_gate)
        {
            _ = _followers.Remove(follower);
        }
    }

    /// <summary>Measures an encoded event.</summary>
    /// <param name="frame">Bytes that start with the event.</param>
    /// <param name="sequence">The event's number.</param>
    /// <returns>The size.</returns>
    private static int Measure(ReadOnlySpan<byte> frame, out uint sequence)
    {
        sequence = new WireReader(frame[(ProtocolLimits.HeaderSize + IdSize)..]).ReadVarint();
        return ProtocolLimits.HeaderSize + BinaryPrimitives.ReadInt32LittleEndian(frame);
    }

    /// <summary>Declines the open questions of a lane that has ended.</summary>
    /// <param name="lane">The lane, or zero for all.</param>
    private void WithdrawQuestions(int lane)
    {
        foreach (var (id, question) in _questions)
        {
            if (lane == 0 || question.Lane == lane)
            {
                Close(id, question.Lane, question.Answer, RunAnswer.Declined);
            }
        }
    }

    /// <summary>Checks whether a lane waits for an answer.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>Whether it does.</returns>
    private bool HasQuestions(int lane)
    {
        foreach (var question in _questions.Values)
        {
            if (question.Lane == lane)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Records an answer and passes it on.</summary>
    /// <param name="questionId">The question.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="target">Receives the answer.</param>
    /// <param name="answer">The answer.</param>
    private void Close(int questionId, int lane, TaskCompletionSource<RunAnswer> target, RunAnswer answer)
    {
        _ = _questions.Remove(questionId);
        var start = Begin(MessageKind.RunApprovalResolved, lane);
        _log.WriteCount(questionId);
        _log.WriteBoolean(answer.IsAllowed);
        WireCodec.WriteStrings(_log, answer.Texts);
        Commit(start);
        _ = target.TrySetResult(answer);
    }

    /// <summary>Records a phase.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="change">The phase.</param>
    private void WritePhase(int lane, PhaseChange change)
    {
        if (lane == 0)
        {
            Phase = change.Phase;
            var kind = change.Phase switch
            {
                RunPhase.Starting => "start",
                RunPhase.Completed => "completion",
                RunPhase.Failed or RunPhase.Cancelled => "failure",
                _ => null,
            };
            if (kind is not null)
            {
                hooks?.Publish(runId, kind);
            }
        }

        var start = Begin(MessageKind.RunPhase, lane);
        _log.WriteCount((int)change.Phase);
        _log.WriteCount((int)change.Failure);
        _log.WriteString(change.Message);
        Commit(start);
    }

    /// <summary>Starts an event.</summary>
    /// <param name="kind">The kind of event.</param>
    /// <param name="lane">The lane.</param>
    /// <returns>Where the event starts.</returns>
    private int Begin(MessageKind kind, int lane)
    {
        var start = _log.BeginFrame(kind);
        _log.WriteGuid(runId);
        _sequence++;
        _log.WriteVarint(_sequence);
        _log.WriteCount(lane);
        return start;
    }

    /// <summary>Finishes an event, sends it and trims the log.</summary>
    /// <param name="start">Where the event starts.</param>
    private void Commit(int start)
    {
        _log.EndFrame(start);
        foreach (var follower in _followers)
        {
            follower.SendEncoded(_log.WrittenSpan[start..]);
        }

        if (_log.Length <= MaxLog)
        {
            return;
        }

        var cut = 0;
        while (_log.Length - cut > TrimmedLog)
        {
            cut += Measure(_log.WrittenSpan[cut..], out _);
        }

        _log.DropFront(cut);
    }

    /// <summary>Finds the first event after a number.</summary>
    /// <param name="sequence">The number.</param>
    /// <returns>Where the event starts.</returns>
    private int FindAfter(uint sequence)
    {
        var position = 0;
        while (position < _log.Length)
        {
            var size = Measure(_log.WrittenSpan[position..], out var current);
            if (current > sequence)
            {
                break;
            }

            position += size;
        }

        return position;
    }
}
