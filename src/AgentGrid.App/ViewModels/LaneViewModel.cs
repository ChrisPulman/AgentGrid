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
internal sealed class LaneViewModel(LaneKey key, LaneInfo info) : ViewModel
{
    /// <summary>The text of the entries.</summary>
    private readonly Transcript _transcript = new();

    /// <summary>Gets the part of the task.</summary>
    public LaneKey Key { get; private set; } = key;

    /// <summary>Gets the title.</summary>
    public string Title => info.Title;

    /// <summary>Gets the node.</summary>
    public string Node { get; private set => Set(ref field, value); } = info.Node;

    /// <summary>Gets the node and its host.</summary>
    public string Place => info.Host.Length > 0 ? $"{Node} on {info.Host}" : Node;

    /// <summary>Gets the entries.</summary>
    public ObservableCollection<TranscriptItem> Items => _transcript.Items;

    /// <summary>Gets the phase.</summary>
    public RunPhase Phase { get; private set; }

    /// <summary>Gets the color of the phase.</summary>
    public Tone Tone { get; private set => Set(ref field, value); }

    /// <summary>Gets the phase in words.</summary>
    public string PhaseText { get; private set => Set(ref field, value); } = "Waiting";

    /// <summary>Gets the time and usage.</summary>
    public string Footer { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the time the agent has worked.</summary>
    private TimeSpan Elapsed { get; set; }

    /// <summary>Gets or sets the tokens the agent has used.</summary>
    private RunUsage Usage { get; set; }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Title}, {Place}, {PhaseText}";

    /// <summary>Shows a request.</summary>
    /// <param name="lane">The part of the task that answers it.</param>
    /// <param name="prompt">The request.</param>
    internal void Begin(LaneKey lane, string prompt)
    {
        Key = lane;
        _transcript.Add(ItemKind.Prompt, prompt);
        SetPhase(new(RunPhase.Queued));
    }

    /// <summary>Shows who leads the task.</summary>
    /// <param name="node">The node.</param>
    internal void SetNode(string node)
    {
        Node = node;
        Raise(nameof(Place));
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
                    _transcript.Add(ItemKind.Activity, activity.Detail.Length > 0 ? $"{activity.Title}: {activity.Detail}" : activity.Title);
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
        RunFailure.Unreachable => "Lost",
        RunFailure.Refused => "Refused",
        _ => "Failed",
    };

    /// <summary>Shows the phase.</summary>
    /// <param name="change">The phase and its reason.</param>
    private void SetPhase(in PhaseChange change)
    {
        _transcript.Complete();
        Phase = change.Phase;
        (PhaseText, Tone) = change.Phase switch
        {
            RunPhase.Queued => ("Waiting", Tone.Idle),
            RunPhase.Starting => ("Starting", Tone.Busy),
            RunPhase.Running => ("Working", Tone.Busy),
            RunPhase.AwaitingApproval => ("Needs you", Tone.Warning),
            RunPhase.Completed => ("Done", Tone.Good),
            RunPhase.Failed => (Describe(change.Failure), Tone.Bad),
            _ => ("Stopped", Tone.Idle),
        };
        if (change.Message.Length == 0)
        {
            return;
        }

        if (change.Phase.IsFinished)
        {
            _transcript.Add(ItemKind.Note, change.Message);
        }
        else
        {
            PhaseText = change.Message;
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
