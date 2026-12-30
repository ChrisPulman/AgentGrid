// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.ViewModels;

/// <summary>Stacks the open questions of a task. One of them is in view, and the answers go out together when none is open any more.</summary>
/// <param name="answer">Sends the answers to one message of an agent.</param>
/// <param name="navigate">Follows a user moving between questions from different agents.</param>
internal sealed class QuestionDeckViewModel(Action<ApprovalViewModel> answer, Action<LaneViewModel, LaneViewModel>? navigate = null) : ViewModel
{
    /// <summary>The questions that have not been sent back.</summary>
    private readonly List<QuestionViewModel> _questions = [];

    /// <summary>Gets the question in view.</summary>
    public QuestionViewModel? Current { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether there is a question.</summary>
    public bool HasQuestions => _questions.Count > 0;

    /// <summary>Gets the number of questions.</summary>
    public int Count => _questions.Count;

    /// <summary>Gets a value indicating whether there is more than one.</summary>
    public bool IsStack => _questions.Count > 1;

    /// <summary>Gets a value indicating whether there is one before it.</summary>
    public bool CanGoBack => Place > 0;

    /// <summary>Gets which of the questions is in view.</summary>
    public string Position => $"Question {Place + 1} of {_questions.Count}{(OpenCount < _questions.Count ? $", {OpenCount} still open" : string.Empty)}";

    /// <summary>Gets what the button for an answer says. The last answer sends all of them.</summary>
    public string NextText => HasOthers ? "Next" : "Send";

    /// <summary>Gets the place of the question in view.</summary>
    private int Place => Current is null ? 0 : _questions.IndexOf(Current);

    /// <summary>Gets the number of questions without an answer.</summary>
    private int OpenCount => _questions.FindAll(static question => !question.IsAnswered).Count;

    /// <summary>Gets a value indicating whether another question than the one in view has no answer.</summary>
    private bool HasOthers => _questions.Exists(question => question != Current && !question.IsAnswered);

    /// <summary>Adds the questions of a message.</summary>
    /// <param name="approval">The message.</param>
    internal void Add(ApprovalViewModel approval)
    {
        _questions.AddRange(approval.Questions);
        Current ??= _questions[0];
        Show();
    }

    /// <summary>Removes the questions of a message that needs no answer any more.</summary>
    /// <param name="approval">The message.</param>
    internal void Remove(ApprovalViewModel approval)
    {
        if (_questions.RemoveAll(question => question.Approval == approval) == 0)
        {
            return;
        }

        if (Current?.Approval == approval)
        {
            Current = FindOpen(0) ?? (_questions.Count > 0 ? _questions[0] : null);
        }

        Show();
        SendWhenDone();
    }

    /// <summary>Removes every question.</summary>
    internal void Clear()
    {
        _questions.Clear();
        Current = null;
        Show();
    }

    /// <summary>Allows it, or gives the answer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Accept() => Decide(isAllowed: true);

    /// <summary>Refuses it, or does not answer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Refuse() => Decide(isAllowed: false);

    /// <summary>Shows the question before.</summary>
    internal void Back()
    {
        if (!CanGoBack)
        {
            return;
        }

        Navigate(_questions[Place - 1]);
        Show();
    }

    /// <summary>Writes down the answers that are not sent yet. A message to the task replaces its cards, and these must not be lost.</summary>
    /// <param name="lane">Who has asked.</param>
    /// <param name="message">What the user writes.</param>
    /// <returns>The message with the answers before it.</returns>
    internal string AddAnswers(LaneViewModel lane, string message)
    {
        var text = new StringBuilder();
        foreach (var question in _questions)
        {
            if (question.IsQuestion && question.IsAnswered && question.IsAllowed && question.Approval.Lane == lane)
            {
                _ = text.Append(question.HasSubject ? $"{question.Subject}: " : string.Empty).Append(question.Text).Append("\nMy answer: ").Append(question.GetText()).Append("\n\n");
            }
        }

        return text.Append(message).ToString();
    }

    /// <summary>Only explicit navigation can change the conversation shown alongside the question.</summary>
    /// <param name="next">The question to show.</param>
    private void Navigate(QuestionViewModel next)
    {
        var previous = Current?.Approval.Lane;
        Current = next;
        if (previous is not null && previous != next.Approval.Lane)
        {
            navigate?.Invoke(previous, next.Approval.Lane);
        }
    }

    /// <summary>Notes the decision and goes to the next question.</summary>
    /// <param name="isAllowed">The decision.</param>
    private void Decide(bool isAllowed)
    {
        if (Current is not { } question)
        {
            return;
        }

        if (isAllowed && question.IsQuestion && (!question.ValidateFiles() || !question.CanAnswer))
        {
            return;
        }

        question.Decide(isAllowed);
        Navigate(FindOpen(Place) ?? question);
        Show();
        SendWhenDone();
    }

    /// <summary>Finds the next question without an answer. The ones before come last.</summary>
    /// <param name="start">Where to begin.</param>
    /// <returns>The question, or <see langword="null"/> when each has its answer.</returns>
    private QuestionViewModel? FindOpen(int start)
    {
        for (var step = 0; step < _questions.Count; step++)
        {
            var question = _questions[(start + step) % _questions.Count];
            if (!question.IsAnswered)
            {
                return question;
            }
        }

        return null;
    }

    /// <summary>Sends all answers when no question is open.</summary>
    private void SendWhenDone()
    {
        if (_questions.Count == 0 || OpenCount > 0)
        {
            return;
        }

        var expired = _questions.Find(static question => question.IsAllowed && !question.ValidateFiles());
        if (expired is not null)
        {
            Current = expired;
            Show();
            return;
        }

        var approvals = _questions.ConvertAll(static question => question.Approval);
        Clear();
        foreach (var approval in approvals)
        {
            // A message with more than one question is here more than once.
            if (approval.IsSent)
            {
                continue;
            }

            approval.IsSent = true;
            answer(approval);
        }
    }

    /// <summary>Tells the views what is in view.</summary>
    private void Show()
    {
        Raise(nameof(HasQuestions));
        Raise(nameof(IsStack));
        Raise(nameof(CanGoBack));
        Raise(nameof(Position));
        Raise(nameof(NextText));
    }
}
