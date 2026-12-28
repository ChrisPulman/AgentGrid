// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Is one question to the user: whether an agent may do something, or something that it wants to know.</summary>
internal sealed partial class QuestionViewModel : ViewModel
{
    /// <summary>What the agent wants to know, or <see langword="null"/> when it asks for a permission.</summary>
    private readonly AgentQuestion? _question;

    /// <summary>Whether the choice changes because the user has made another one.</summary>
    private bool _isChanging;

    /// <summary>Initializes a new instance of the <see cref="QuestionViewModel"/> class.</summary>
    /// <param name="approval">The message of the agent that holds the question.</param>
    /// <param name="question">What the agent wants to know, or <see langword="null"/> when it asks for a permission.</param>
    public QuestionViewModel(ApprovalViewModel approval, AgentQuestion? question)
    {
        Approval = approval;
        _question = question;
        Options = question is null ? [] : Array.ConvertAll(question.Options, option => new OptionViewModel(option, OnChosen));
    }

    /// <summary>Gets the message of the agent that holds the question.</summary>
    public ApprovalViewModel Approval { get; }

    /// <summary>Gets a value indicating whether the agent only asks whether it may do something.</summary>
    public bool IsPermission => _question is null;

    /// <summary>Gets a value indicating whether the agent wants to know something.</summary>
    public bool IsQuestion => _question is not null;

    /// <summary>Gets what the agent wants to do, or the question.</summary>
    public string Text => _question is null ? Approval.Detail : _question.Text;

    /// <summary>Gets the subject, or an empty string.</summary>
    public string Subject => _question?.Title ?? string.Empty;

    /// <summary>Gets a value indicating whether the question has a subject.</summary>
    public bool HasSubject => Subject.Length > 0;

    /// <summary>Gets a value indicating whether more than one answer may be chosen.</summary>
    public bool IsMultiple => _question is { IsMultiple: true };

    /// <summary>Gets the answers that the agent suggests.</summary>
    public OptionViewModel[] Options { get; }

    /// <summary>Gets what the box for the user's own words says while it is empty.</summary>
    public string OwnHint => Options.Length > 0 ? "Or write your own answer" : "Your answer";

    /// <summary>Gets or sets the user's own words.</summary>
    public string? Own
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            if (!IsMultiple && !string.IsNullOrWhiteSpace(value))
            {
                Clear(null);
            }

            ShowState();
        }
    }

    /// <summary>Gets a value indicating whether there is an answer that can be given.</summary>
    public bool CanAnswer => HasValidFiles && (GetText().Length > 0);

    /// <summary>Gets a value indicating whether the user has answered it.</summary>
    public bool IsAnswered { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the agent may do it, or gets its answer.</summary>
    public bool IsAllowed { get; private set => Set(ref field, value); }

    /// <summary>Gets the answer in words.</summary>
    /// <returns>The answer, or an empty string.</returns>
    internal string GetText()
    {
        var parts = new List<string>();
        foreach (var option in Options)
        {
            if (option.IsChosen)
            {
                parts.Add(option.Label);
            }
        }

        if (!string.IsNullOrWhiteSpace(Own))
        {
            parts.Add(Own.Trim());
        }

        return WithFiles(string.Join(", ", parts));
    }

    /// <summary>Remembers what the user has decided.</summary>
    /// <param name="isAllowed">Whether the agent may do it, or gets its answer.</param>
    internal void Decide(bool isAllowed) => (IsAllowed, IsAnswered) = (isAllowed, true);

    /// <summary>Follows a choice. Another choice ends the one before when there can be only one.</summary>
    /// <param name="chosen">The answer that was chosen or not chosen any more.</param>
    private void OnChosen(OptionViewModel chosen)
    {
        if (_isChanging)
        {
            return;
        }

        if (chosen.IsChosen && !IsMultiple)
        {
            Clear(chosen);
            Own = string.Empty;
        }

        ShowState();
    }

    /// <summary>Ends the choice of every other answer.</summary>
    /// <param name="kept">The answer that stays.</param>
    private void Clear(OptionViewModel? kept)
    {
        _isChanging = true;
        foreach (var option in Options)
        {
            option.IsChosen = option == kept;
        }

        _isChanging = false;
    }

    /// <summary>Tells the views that there may be an answer now. A changed answer has to be given again.</summary>
    private void ShowState()
    {
        IsAnswered = false;
        Raise(nameof(CanAnswer));
    }
}
