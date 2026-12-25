// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Is a question of an agent that waits for the user.</summary>
/// <param name="lane">The part of the task that asks.</param>
/// <param name="number">The number of the question.</param>
/// <param name="activity">What the agent wants to do.</param>
/// <param name="answer">Sends the answer.</param>
internal sealed class ApprovalViewModel(
    LaneViewModel lane,
    int number,
    RunActivity activity,
    Action<ApprovalViewModel, bool> answer) : ViewModel
{
    /// <summary>Gets the part of the task that asks.</summary>
    public LaneViewModel Lane => lane;

    /// <summary>Gets the number of the question.</summary>
    public int Number => number;

    /// <summary>Gets who asks for what. The computer belongs to it, because the same agent can be on several ones.</summary>
    public string Title => $"{lane.Place} asks: {activity.Title}";

    /// <summary>Gets the details.</summary>
    public string Detail => activity.Detail;

    /// <summary>Shows who asks now, because another orchestrator took over.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowNode() => Raise(nameof(Title));

    /// <summary>Allows it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Allow() => answer(this, true);

    /// <summary>Refuses it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Deny() => answer(this, false);
}
