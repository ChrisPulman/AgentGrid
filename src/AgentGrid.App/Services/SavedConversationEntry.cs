// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>A durable operation in a conversation, including requests and host events.</summary>
internal sealed record SavedConversationEntry
{
    /// <summary>Gets the host responsible for the operation.</summary>
    public Guid HostId { get; init; }

    /// <summary>Gets a request, when this entry begins a task.</summary>
    public RunSummary? Summary { get; init; }

    /// <summary>Gets whether this request starts another host log for the same task.</summary>
    public bool Restarts { get; init; }

    /// <summary>Gets the event kind.</summary>
    public FeedKind Kind { get; init; }

    /// <summary>Gets the event's lane.</summary>
    public LaneKey Lane { get; init; }

    /// <summary>Gets the question identifier.</summary>
    public int Number { get; init; }

    /// <summary>Gets the last host event represented by this entry.</summary>
    public uint Sequence { get; init; }

    /// <summary>Gets text or a session identifier.</summary>
    public string? Text { get; init; }

    /// <summary>Gets a new lane.</summary>
    public LaneInfo? Info { get; init; }

    /// <summary>Gets a phase change.</summary>
    public PhaseChange? Phase { get; init; }

    /// <summary>Gets a tool activity.</summary>
    public RunActivity? Activity { get; init; }

    /// <summary>Gets a question.</summary>
    public RunQuestion? Question { get; init; }

    /// <summary>Gets an answer.</summary>
    public RunAnswer? Answer { get; init; }

    /// <summary>Gets usage.</summary>
    public RunUsage? Usage { get; init; }

    /// <summary>Gets progress.</summary>
    public RunProgress? Progress { get; init; }

    /// <summary>Copies an event independently of mutable inbox text.</summary>
    /// <param name="item">The event.</param>
    /// <returns>The durable event.</returns>
    internal static SavedConversationEntry From(in FeedEvent item) => new()
    {
        HostId = item.HostId, Kind = item.Kind, Lane = item.Lane, Number = item.Number, Sequence = item.Sequence,
        Text = item.Text?.ToString() ?? item.Value as string,
        Info = item.Value as LaneInfo, Phase = item.Value is PhaseChange phase ? phase : null,
        Activity = item.Value is RunActivity activity ? ForHistory(activity) : null, Question = item.Value as RunQuestion,
        Answer = item.Value is RunAnswer answer ? answer : null,
        Usage = item.Value is RunUsage usage ? usage : null,
        Progress = item.Value is RunProgress progress ? progress : null,
    };

    /// <summary>Recreates an event for the existing display logic.</summary>
    /// <returns>The event.</returns>
    internal FeedEvent CreateEvent() => new(
        HostId,
        Kind,
        Lane,
        Number,
        Kind is FeedKind.Answer or FeedKind.Reasoning ? new StringBuilder(Text) : null,
        Kind switch
        {
            FeedKind.Lane => Info, FeedKind.Phase => Phase, FeedKind.Activity => Activity,
            FeedKind.Approval => Question, FeedKind.Resolved => Answer, FeedKind.Session => Text,
            FeedKind.Usage => Usage, FeedKind.Progress => Progress, _ => null,
        }) { Sequence = Sequence };

    /// <summary>Omits control capabilities from saved conversations.</summary>
    /// <param name="activity">Live activity.</param>
    /// <returns>The display fields.</returns>
    private static RunActivity ForHistory(in RunActivity activity) => activity.Child is { } child
        ? activity with { Child = child with { ControlId = Guid.Empty, CanMessage = false } }
        : activity;
}
