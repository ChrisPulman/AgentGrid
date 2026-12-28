// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows the orchestrator or one sub-task.</summary>
/// <param name="key">The part of the task.</param>
/// <param name="info">Who works on what.</param>
internal sealed partial class LaneViewModel(LaneKey key, LaneInfo info) : ViewModel
{
    /// <summary>The initial task-wide usage label before a report arrives.</summary>
    private const string UnknownTaskUsage = "Reported task usage unavailable. Estimated cost unavailable.";

    /// <summary>The text of the entries.</summary>
    private readonly Transcript _transcript = new();

    /// <summary>The open questions, so that the answers can be shown with them.</summary>
    private readonly Dictionary<int, RunQuestion> _questions = [];

    /// <summary>Gets the part of the task.</summary>
    public LaneKey Key { get; private set; } = key;

    /// <summary>Gets the title.</summary>
    public string Title => info.Title;

    /// <summary>Gets the plan label, falling back to an assignment number for older recordings.</summary>
    public string Badge
    {
        get
        {
            if (Key.Lane == 0)
            {
                return string.Empty;
            }

            return info.WorkerLabel.Length > 0 ? info.WorkerLabel : $"#{Key.Lane}";
        }
    }

    /// <summary>Gets the plan assignment and the selected node, including the host.</summary>
    public string Assignment => info.AssignmentId.Length > 0 ? $"{Badge} · {info.AssignmentId} · {Place}" : $"{Badge} {Place}".Trim();

    /// <summary>Gets the compact provider and model description without an installation path.</summary>
    public string Provider
    {
        get
        {
            var path = Node.IndexOf(" (", StringComparison.Ordinal);
            var name = path > 0 ? Node[..path] : Node;
            return info.Model.Length > 0 ? $"{name} · {info.Model}" : name;
        }
    }

    /// <summary>Gets the node.</summary>
    public string Node { get; private set => Set(ref field, value); } = info.Node;

    /// <summary>Gets the node and its host.</summary>
    public string Place => info.Host.Length > 0 ? $"{Node} on {info.Host}" : Node;

    /// <summary>Gets the computer responsible for this lane.</summary>
    public string Computer => info.Host;

    /// <summary>Gets what the agent does now or did last.</summary>
    public string Latest { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the model.</summary>
    public string Model => info.Model.Length > 0 ? info.Model : "The agent's own model";

    /// <summary>Gets what the agent was asked, shortened for a tool tip.</summary>
    public string Request
    {
        get
        {
            const int MaxLength = 600;
            var text = info.Prompt.Trim();
            return text.Length > MaxLength ? $"{text[..MaxLength]}…" : text;
        }
    }

    /// <summary>Gets a value indicating whether there is something about it that a card does not show.</summary>
    public bool HasRequest => info.Prompt.Length > 0;

    /// <summary>Gets the group in which its card belongs.</summary>
    public LaneGroup Group => Phase switch
    {
        RunPhase.AwaitingApproval => LaneGroup.Asking,
        RunPhase.Starting or RunPhase.Running or RunPhase.Pausing => LaneGroup.Working,
        RunPhase.Queued or RunPhase.Paused => LaneGroup.Waiting,
        _ => LaneGroup.Finished,
    };

    /// <summary>Gets the entries.</summary>
    public ObservableCollection<TranscriptItem> Items => _transcript.Items;

    /// <summary>Gets the phase.</summary>
    public RunPhase Phase { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the work is held back until a computer has disk space again.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Gets the color of the phase.</summary>
    public Tone Tone { get; private set => Set(ref field, value); }

    /// <summary>Gets the phase in words.</summary>
    public string PhaseText { get; private set => Set(ref field, value); } = "Waiting";

    /// <summary>Gets the latest task-wide usage snapshot, including unavailable data and supplied cost estimates.</summary>
    public string TaskUsageSummary { get; private set => Set(ref field, value); } = UnknownTaskUsage;

    /// <summary>Gets the time and usage.</summary>
    public string Footer { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the recorded worker identity for matching the Grid.</summary>
    internal (Guid Host, string Installation) Worker => (info.WorkerHostId, info.InstallationId);

    /// <summary>Gets or sets the time the agent has worked.</summary>
    private TimeSpan Elapsed { get; set; }

    /// <summary>Gets or sets the tokens the agent has used.</summary>
    private RunUsage Usage { get; set; }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Title}, {Assignment}, {PhaseText}";

    /// <summary>Shows a request.</summary>
    /// <param name="lane">The part of the task that answers it.</param>
    /// <param name="prompt">The request, or null when reconnecting to a retained request.</param>
    internal void Begin(LaneKey lane, string? prompt)
    {
        EndChildren();
        Key = lane;
        TaskUsageSummary = UnknownTaskUsage;
        if (prompt is not null)
        {
            _transcript.Add(ItemKind.Prompt, prompt);
        }

        SetPhase(new(RunPhase.Queued));
    }

    /// <summary>Shows who leads the task.</summary>
    /// <param name="node">The node.</param>
    internal void SetNode(string node)
    {
        Node = node;
        Raise(nameof(Place));
        Raise(nameof(Provider));
        Raise(nameof(Assignment));
    }

    /// <summary>Collects the answer to the current request, for a follow-up.</summary>
    /// <returns>The answer.</returns>
    internal string GetAnswer()
    {
        var parts = new List<string>();
        foreach (var item in Items)
        {
            if (item.IsPrompt)
            {
                parts.Clear();
            }
            else if (!item.IsQuiet)
            {
                parts.Add(item.Text);
            }
        }

        return string.Join("\n\n", parts);
    }

    /// <summary>Removes the current request and what followed it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Rewind() => _transcript.Rewind();

    /// <summary>Ends the part, because its host does not know it any more.</summary>
    /// <param name="reason">Why.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Lose(string reason) => SetPhase(new(RunPhase.Failed, RunFailure.Unreachable, reason));

    /// <summary>Applies an event.</summary>
    /// <param name="item">The event.</param>
    internal void Apply(in FeedEvent item)
    {
        switch (item)
        {
            case { Kind: FeedKind.Answer, Text: { } text }:
                {
                    _transcript.Append(ItemKind.Answer, text);
                    break;
                }

            case { Kind: FeedKind.Reasoning, Text: { } text }:
                {
                    _transcript.Append(ItemKind.Reasoning, text);
                    break;
                }

            case { Value: PhaseChange change }:
                {
                    SetPhase(change);
                    break;
                }

            case { Kind: FeedKind.Activity, Value: RunActivity activity }:
                {
                    ShowActivity(activity);
                    break;
                }

            case { Kind: FeedKind.Approval, Value: RunQuestion question }:
                {
                    _questions[item.Number] = question;
                    break;
                }

            case { Kind: FeedKind.Resolved, Value: RunAnswer answer }:
                {
                    ShowAnswer(item.Number, answer);
                    break;
                }

            case { Value: RunUsage usage }:
                {
                    Usage = usage;
                    ShowFooter();
                    break;
                }

            case { Value: RunProgress progress }:
                {
                    Elapsed = TimeSpan.FromSeconds(progress.ElapsedSeconds);
                    ShowFooter();
                    break;
                }
        }
    }

    /// <summary>Describes why a node stopped.</summary>
    /// <param name="failure">The reason.</param>
    /// <returns>The description.</returns>
    private static string Describe(RunFailure failure) => failure switch
    {
        RunFailure.UsageLimit => "No usage left",
        RunFailure.HostCapacity => "Host too busy",
        RunFailure.DiskFull => "No disk space left",
        RunFailure.Unreachable => "Lost",
        RunFailure.Refused => "Refused",
        _ => "Failed",
    };

    /// <summary>Shows what the agent does. What AgentGrid itself has to say about the work is not part of the agent's steps.</summary>
    /// <param name="activity">The step.</param>
    private void ShowActivity(in RunActivity activity)
    {
        if (activity.Child is { } child)
        {
            ShowChild(child);
            return;
        }

        if (activity.Title == RunActivity.TaskUsage)
        {
            TaskUsageSummary = activity.Detail;
            return;
        }

        if (activity.Title == RunActivity.UserMessage)
        {
            _transcript.Add(ItemKind.Message, activity.Detail);
            return;
        }

        if (activity.Title is "New orchestrator" or "Skipped" or "Project")
        {
            _transcript.Add(ItemKind.Note, $"{activity.Title}: {activity.Detail}");
            return;
        }

        _transcript.Add(activity);
        Latest = _transcript.Items[^1].Text;
    }

    /// <summary>Shows a question of the agent together with the answer.</summary>
    /// <param name="number">The number of the question.</param>
    /// <param name="answer">The answer.</param>
    private void ShowAnswer(int number, RunAnswer answer)
    {
        if (!_questions.Remove(number, out var asked))
        {
            return;
        }

        if (asked.Questions.Length == 0 || !answer.IsAllowed)
        {
            var refusal = asked.Questions.Length == 0 ? "Not allowed" : "Not answered";
            _transcript.Add(ItemKind.Note, $"{(answer.IsAllowed ? "Allowed" : refusal)}: {asked.Activity.Title}, {asked.Activity.Detail}");
            return;
        }

        for (var index = 0; index < asked.Questions.Length; index++)
        {
            _transcript.Add(ItemKind.Note, $"{asked.Questions[index].Text}\nYour answer: {answer.GetText(index)}");
        }
    }

    /// <summary>Shows the phase.</summary>
    /// <param name="change">The phase and its reason.</param>
    private void SetPhase(in PhaseChange change)
    {
        _transcript.Complete();
        var wasPaused = IsPaused;
        Phase = change.Phase;
        CheckChildren();

        IsPaused = change is { Phase: RunPhase.Queued, Failure: RunFailure.DiskFull };
        (PhaseText, Tone) = change.Phase switch
        {
            RunPhase.Queued when change.Failure == RunFailure.DiskFull => ("Paused", Tone.Warning),
            RunPhase.Queued => ("Waiting", Tone.Idle),
            RunPhase.Starting => ("Starting", Tone.Busy),
            RunPhase.Running => ("Working", Tone.Busy),
            RunPhase.AwaitingApproval => ("Needs you", Tone.Warning),
            RunPhase.Pausing => ("Pausing", Tone.Warning),
            RunPhase.Paused => ("Paused", Tone.Warning),
            RunPhase.Completed => ("Done", Tone.Good),
            RunPhase.Failed => (Describe(change.Failure), Tone.Bad),
            _ => ("Stopped", Tone.Idle),
        };
        if (change.Message.Length == 0)
        {
            return;
        }

        if (change.Phase.IsFinished || (IsPaused && !wasPaused))
        {
            _transcript.Add(ItemKind.Note, change.Message);
        }

        if (!change.Phase.IsFinished)
        {
            PhaseText = IsPaused ? $"Paused: {change.Message}" : change.Message;
        }
    }

    /// <summary>Shows the time and usage.</summary>
    private void ShowFooter()
    {
        const int Thousand = 1000;
        var time = Elapsed > TimeSpan.Zero ? Elapsed.ToString(Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture) : string.Empty;
        var tokens = Usage.OutputTokens > 0 ? $"{(Usage.InputTokens + Usage.OutputTokens + Thousand - 1) / Thousand}k tokens" : string.Empty;
        Footer = time.Length > 0 && tokens.Length > 0 ? $"{time}, {tokens}" : time + tokens;
    }
}
