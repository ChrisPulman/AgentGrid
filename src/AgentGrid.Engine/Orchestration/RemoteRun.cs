// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Follows a run on any host, mirrors it into the task's log and keeps its answer.</summary>
/// <param name="request">The run.</param>
/// <param name="log">The task's log.</param>
/// <param name="lane">The lane in that log.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class RemoteRun(
    RunRequest request,
    RunLog log,
    int lane,
    TimeProvider timeProvider) : IDisposable
{
    /// <summary>The maximum wait for a worker clarification in seconds.</summary>
    private const int ClarificationSeconds = 45;

    /// <summary>The bounded private response wait in seconds.</summary>
    private const int MemoryTimeoutSeconds = 30;

    /// <summary>The maximum private requests admitted per run.</summary>
    private const int MaxMemoryRequests = 4096;

    /// <summary>The most text to keep.</summary>
    private const int MaxText = 1024 * 1024;

    /// <summary>The text to keep once the limit is passed.</summary>
    private const int TrimmedText = MaxText / 2;

    /// <summary>Limits additional leader calls made by a single worker attempt.</summary>
    private const int MaxClarifications = 4;

    /// <summary>Completes when the run ends.</summary>
    private readonly TaskCompletionSource<PhaseChange> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Links the host's questions to the task's questions.</summary>
    private readonly ConcurrentDictionary<int, int> _questions = [];

    /// <summary>Private request identifiers already handled, preventing replayed writes.</summary>
    private readonly ConcurrentDictionary<int, byte> _memoryRequests = new();

    /// <summary>Holds concurrent field requests in arrival order for the leader's serialized turns.</summary>
    private readonly List<WorkerInquiry> _inquiries = [];

    /// <summary>Guards the text and the worker's active inquiries.</summary>
    private readonly Lock _gate = new();

    /// <summary>The agent's text.</summary>
    private readonly FrameBuffer _text = new();

    /// <summary>How many routine clarifications the worker has already requested.</summary>
    private int _consultations;

    /// <summary>Whether the current route has been retired.</summary>
    private bool _retired;

    /// <summary>The last phase reported by the node.</summary>
    private volatile RunPhase _phase;

    /// <summary>When the host last reported about the run.</summary>
    private long _contactAt = timeProvider.GetTimestamp();

    /// <summary>Where the text after the last tool use starts.</summary>
    private int _segment;

    /// <summary>The last cumulative report for this physical run.</summary>
    private RunUsage? _reportedUsage;

    /// <summary>Gets the worker question awaiting the task leader.</summary>
    public WorkerInquiry? Inquiry
    {
        get
        {
            lock (_gate)
            {
                return _inquiries.Find(static item => !item.Reply.IsCompleted);
            }
        }
    }

    /// <summary>Gets a value indicating whether this run is a delegated worker.</summary>
    public bool IsWorker { get; init; }

    /// <summary>Gets a value indicating whether this is a read-only clarification turn.</summary>
    public bool IsConsultation { get; init; }

    /// <summary>Gets the run.</summary>
    public RunRequest Request => request;

    /// <summary>Gets the lane in the task's log.</summary>
    public int Lane => lane;

    /// <summary>Gets a value indicating whether another orchestrator started the run.</summary>
    public bool IsAdopted { get; init; }

    /// <summary>Gets what earlier turns of the same agent have taken.</summary>
    public RunTotals Before { get; init; }

    /// <summary>Gets the method that reads each part of the answer as soon as it is complete.</summary>
    public Action<string>? PartWritten { get; init; }

    /// <summary>Gets the cumulative provider report for this physical attempt, or null when unavailable.</summary>
    public RunUsage? ReportedUsage
    {
        get
        {
            lock (_gate)
            {
                return _reportedUsage;
            }
        }
    }

    /// <summary>Gets what this turn and the earlier ones have taken.</summary>
    public RunTotals Totals { get; private set; }

    /// <summary>Gets the number of the last event.</summary>
    public uint Sequence { get; private set; }

    /// <summary>Gets the phase.</summary>
    public RunPhase Phase => _phase;

    /// <summary>Gets how long the agent has been silent.</summary>
    public TimeSpan Silence { get; private set; }

    /// <summary>Gets the conversation, or an empty string.</summary>
    public string Session { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the agent has done something, so that its conversation contains the prompt.</summary>
    public bool HasBegun { get; private set; }

    /// <summary>Gets a task that ends with the run.</summary>
    public Task<PhaseChange> Completion => _completion.Task;

    /// <summary>Gets how long ago the host last reported about the run.</summary>
    public TimeSpan SinceContact => timeProvider.GetElapsedTime(Volatile.Read(ref _contactAt));

    /// <summary>Gets the host identity for task-scoped transport observations.</summary>
    internal Guid ProviderHost { get; private set; }

    /// <summary>Gets the leader's private memory service.</summary>
    internal Func<string, string, CancellationToken, Task<string>>? MemoryCall { get; init; }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            Retire();
            _text.Dispose();
        }
    }

    /// <summary>Remembers the selected route while the peer catalog is connected.</summary>
    /// <param name="host">Executing peer.</param>
    internal void SelectProvider(PeerHost host)
    {
        if (!request.SharedMemory || host.FindAgent(request.InstallationId) is not { } agent)
        {
            return;
        }

        ProviderHost = host.Member.HostId;
        log.MemoryModes.Select(ProviderHost, agent, host.Member.Name);
    }

    /// <summary>Decides whether an event is new.</summary>
    /// <param name="sequence">The event's number.</param>
    /// <returns>Whether it is.</returns>
    internal bool Accept(uint sequence)
    {
        if (sequence <= Sequence)
        {
            return false;
        }

        Sequence = sequence;
        Volatile.Write(ref _contactAt, timeProvider.GetTimestamp());
        return true;
    }

    /// <summary>Handles a new phase.</summary>
    /// <param name="change">The phase.</param>
    internal void OnPhase(PhaseChange change)
    {
        if (Phase == RunPhase.Paused)
        {
            Silence = TimeSpan.Zero;

            // Keep partial output in the transcript but parse the resumed answer separately.
            lock (_gate)
            {
                _segment = _text.Length;
            }
        }

        if (!change.Phase.IsFinished)
        {
            // Only the coordinator can report that every lane has paused.
            if (lane != 0 || change.Phase is not (RunPhase.Paused or RunPhase.Pausing))
            {
                log.SetPhase(lane, change);
            }

            _phase = change.Phase;
            return;
        }

        _phase = change.Phase;
        lock (_gate)
        {
            Retire();
        }

        foreach (var (_, question) in _questions)
        {
            // Nobody waits for these answers any more.
            log.Resolve(question, RunAnswer.Declined);
        }

        // Lane zero belongs to the task, which goes on after a turn of its orchestrator.
        if (lane != 0 && change.Phase != RunPhase.Failed)
        {
            log.SetPhase(lane, change);
        }

        _ = _completion.TrySetResult(change);
    }

    /// <summary>Handles text.</summary>
    /// <param name="channel">The kind of text.</param>
    /// <param name="utf8">The text.</param>
    internal void OnText(OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        HasBegun = true;
        if (!IsConsultation)
        {
            log.Text(lane, channel, utf8);
        }

        if (channel != OutputChannel.Answer)
        {
            return;
        }

        lock (_gate)
        {
            _text.WriteRaw(utf8);
            if (_text.Length <= MaxText)
            {
                return;
            }

            var cut = _text.Length - TrimmedText;
            _text.DropFront(cut);
            _segment = Math.Max(0, _segment - cut);
        }
    }

    /// <summary>Handles a tool being used.</summary>
    /// <param name="activity">The activity.</param>
    internal void OnActivity(RunActivity activity)
    {
        HasBegun = true;
        log.MemoryModes.Observe(ProviderHost, request, activity);
        log.Activity(lane, activity);
        if (activity.Child is not null)
        {
            return;
        }

        var part = string.Empty;
        lock (_gate)
        {
            if (PartWritten is not null && _segment < _text.Length)
            {
                part = Encoding.UTF8.GetString(_text.WrittenSpan[_segment..]);
            }

            _segment = _text.Length;
        }

        if (part.Length > 0)
        {
            PartWritten?.Invoke(part);
        }
    }

    /// <summary>Passes a question to the user.</summary>
    /// <param name="approvalId">The host's number of the question.</param>
    /// <param name="question">What the agent wants.</param>
    /// <returns>The answer.</returns>
    internal Task<RunAnswer> AskAsync(int approvalId, RunQuestion question)
    {
        if (approvalId >= (1 << 30) || question.MemoryOperation.Length > 0 || question.MemoryText.Length > 0)
        {
            return AskMemoryAsync(approvalId, question);
        }

        if (IsConsultation)
        {
            return Task.FromResult(RunAnswer.Declined);
        }

        Task<RunAnswer> result;
        lock (_gate)
        {
            if (_retired)
            {
                return Task.FromResult(RunAnswer.Declined);
            }

            if (IsWorker && _consultations < MaxClarifications && WorkerInquiry.CanConsult(question))
            {
                _consultations++;
                var pending = new WorkerInquiry(approvalId, question.Questions);
                _inquiries.Add(pending);
                result = ConsultAsync(pending, question);
            }
            else
            {
                result = AskUser(approvalId, question);
            }
        }

        return result;
    }

    /// <summary>Handles an answered question.</summary>
    /// <param name="approvalId">The host's number of the question.</param>
    /// <param name="answer">The answer.</param>
    internal void OnApprovalResolved(int approvalId, RunAnswer answer)
    {
        lock (_gate)
        {
            if (_inquiries.Find(item => item.Number == approvalId) is { } inquiry)
            {
                _ = _inquiries.Remove(inquiry);
                _ = inquiry.Complete(RunAnswer.Declined);
            }
        }

        if (_questions.TryRemove(approvalId, out var question))
        {
            log.Resolve(question, answer);
        }
    }

    /// <summary>Handles the conversation identifier.</summary>
    /// <param name="sessionId">The identifier.</param>
    internal void OnSession(string sessionId)
    {
        Session = sessionId;
        if (!IsConsultation)
        {
            log.Session(lane, sessionId);
        }
    }

    /// <summary>Handles token usage.</summary>
    /// <param name="usage">The usage.</param>
    internal void OnUsage(RunUsage usage)
    {
        lock (_gate)
        {
            _reportedUsage = usage;
        }

        usage = Before.Add(usage);
        Totals = Totals with { Usage = usage };
        log.Usage(lane, usage);
    }

    /// <summary>Handles a sign of life.</summary>
    /// <param name="progress">The progress.</param>
    internal void OnProgress(RunProgress progress)
    {
        Volatile.Write(ref _contactAt, timeProvider.GetTimestamp());
        Silence = TimeSpan.FromSeconds(progress.SilentSeconds);
        progress = Before.Add(progress);
        Totals = Totals with { Seconds = progress.ElapsedSeconds };
        log.Report(lane, progress);
    }

    /// <summary>Gets the agent's final answer: the text after its last tool use, or all text when there is none.</summary>
    /// <returns>The answer.</returns>
    internal string GetAnswer()
    {
        lock (_gate)
        {
            var last = Encoding.UTF8.GetString(_text.WrittenSpan[_segment..]).Trim();
            return last.Length > 0 ? last : Encoding.UTF8.GetString(_text.WrittenSpan).Trim();
        }
    }

    /// <summary>Withdraws an outstanding inquiry before this physical worker is released.</summary>
    private void Retire()
    {
        _retired = true;
        foreach (var inquiry in _inquiries)
        {
            _ = inquiry.Complete(RunAnswer.Declined);
        }

        _inquiries.Clear();
    }

    /// <summary>Waits a bounded time even when all leader slots are occupied by workers.</summary>
    /// <param name="pending">The exact request.</param>
    /// <param name="question">The original form.</param>
    /// <returns>The contextual answer or the user's response.</returns>
    private async Task<RunAnswer> ConsultAsync(WorkerInquiry pending, RunQuestion question)
    {
        try
        {
            _ = await pending.Reply.WaitAsync(TimeSpan.FromSeconds(ClarificationSeconds), timeProvider).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _ = pending.Complete(null);
        }

        var reply = await pending.Reply.ConfigureAwait(false);
        Task<RunAnswer> user;
        lock (_gate)
        {
            if (_retired || !_inquiries.Remove(pending))
            {
                return RunAnswer.Declined;
            }

            if (reply is { } answer)
            {
                return answer;
            }

            user = AskUser(pending.Number, question);
        }

        return await user.ConfigureAwait(false);
    }

    /// <summary>Retains the original lane and permission payload when the orchestrator needs the user.</summary>
    /// <param name="approvalId">The worker's approval number.</param>
    /// <param name="question">The original request.</param>
    /// <returns>The user's decision.</returns>
    private Task<RunAnswer> AskUser(int approvalId, RunQuestion question)
    {
        var answer = log.AskAsync(lane, question, out var number);
        _questions[approvalId] = number;
        return answer;
    }

    /// <summary>Executes a private memory request once without recording an approval.</summary>
    /// <param name="approvalId">The transient request identifier.</param>
    /// <param name="question">The private operation and input.</param>
    /// <returns>The private result or a generic decline.</returns>
    private async Task<RunAnswer> AskMemoryAsync(int approvalId, RunQuestion question)
    {
        lock (_gate)
        {
            if (approvalId < (1 << 30) || question.MemoryOperation.Length == 0 || MemoryCall is null
                || _memoryRequests.Count >= MaxMemoryRequests || !_memoryRequests.TryAdd(approvalId, 0))
            {
                return RunAnswer.Declined;
            }
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(MemoryTimeoutSeconds));
        try
        {
            var text = await MemoryCall(question.MemoryOperation, question.MemoryText, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
            return new(true, [text]);
        }
        catch (Exception)
        {
            return RunAnswer.Declined;
        }
    }
}
