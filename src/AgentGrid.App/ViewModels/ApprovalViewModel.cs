// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Is a message of an agent that waits for the user. It asks for a permission, or holds one or more questions.</summary>
internal sealed class ApprovalViewModel : ViewModel
{
    /// <summary>What the agent wants.</summary>
    private readonly RunQuestion _question;

    /// <summary>Initializes a new instance of the <see cref="ApprovalViewModel"/> class.</summary>
    /// <param name="lane">The part of the task that asks.</param>
    /// <param name="number">The number of the message.</param>
    /// <param name="question">What the agent wants.</param>
    public ApprovalViewModel(LaneViewModel lane, int number, RunQuestion question) => (Lane, Number, _question) = (lane, number, question);

    /// <summary>Gets the part of the task that asks.</summary>
    public LaneViewModel Lane { get; }

    /// <summary>Gets the number of the message.</summary>
    public int Number { get; }

    /// <summary>Gets the questions.</summary>
    public QuestionViewModel[] Questions => field ??= _question.Questions.Length == 0
        ? [new(this, null)]
        : Array.ConvertAll(_question.Questions, item => new QuestionViewModel(this, item));

    /// <summary>Gets who asks for what. The computer belongs to it, because the same agent can be on several ones.</summary>
    public string Title => _question.Questions.Length == 0 ? $"{Lane.Assignment} asks: {_question.Activity.Title}" : $"{Lane.Assignment} asks";

    /// <summary>Gets the details.</summary>
    public string Detail => _question.Activity.Detail;

    /// <summary>Gets or sets a value indicating whether the answers are on their way.</summary>
    public bool IsSent { get; set; }

    /// <summary>Gets the project whose local attachment rules apply.</summary>
    internal Guid ProjectId { get; init; }

    /// <summary>Shows who asks now, because another orchestrator took over.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowNode() => Raise(nameof(Title));

    /// <summary>Collects the answers.</summary>
    /// <returns>The answers.</returns>
    internal RunAnswer GetAnswer()
    {
        // One question that the user does not want to answer turns down all of the message.
        var isAllowed = Array.TrueForAll(Questions, static question => question.IsAllowed);
        return new(isAllowed, isAllowed && _question.Questions.Length > 0 ? Array.ConvertAll(Questions, static question => question.GetText()) : []);
    }
}
