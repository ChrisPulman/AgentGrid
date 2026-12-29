// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Mobile;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.Mobile.Views;

/// <summary>Task review, files and deliberate live consent.</summary>
internal sealed partial class PhoneView
{
    /// <summary>Shows the selected task answer, questions, changes and follow-up.</summary>
    private void Detail()
    {
        _body.Children.Add(Action("All tasks", PhoneAction.Back, () =>
        {
            SelectTask(Guid.Empty);
            Render();
        }));
        var detail = _session.Detail;
        if (detail is null || detail.Task.TaskId != _selected)
        {
            var task = Array.Find(_session.Tasks, task => task.TaskId == _selected);
            if (task is null)
            {
                _body.Children.Add(Card("Loading task", "Reconnect to your desktop to see the latest work."));
                return;
            }

            _body.Children.Add(Card(task.Title, task.Status));
            _body.Children.Add(Label("Reconnect to load the latest answer, requests and changes. You can queue a follow-up for this cached task.", Size14, Muted));
            FollowUp(task.TaskId);
            return;
        }

        _body.Children.Add(Card(detail.Task.Title, detail.Task.Status));
        _body.Children.Add(Label("LATEST ANSWER", Size12, Accent));
        _answerText = new() { Text = AnswerText(detail.Answer), TextWrapping = TextWrapping.Wrap, FontSize = Size15, Foreground = Brush.Parse("#F0F4FC") };
        _body.Children.Add(_answerText);
        Questions(detail);
        Files(detail);
        FollowUp(detail.Task.TaskId);
    }

    /// <summary>Shows the composer for the selected cached task without requiring its detail.</summary>
    /// <param name="taskId">The original follow-up destination.</param>
    private void FollowUp(Guid taskId)
    {
        _body.Children.Add(Label("FOLLOW UP", Size12, Accent));
        _body.Children.Add(_message);
        _body.Children.Add(Action("Send or queue follow-up", PhoneAction.Send, () => Run(async token =>
        {
            if (string.IsNullOrWhiteSpace(_message.Text))
            {
                _status.Text = "Write a follow-up first.";
                return;
            }

            if (_selected != taskId)
            {
                return;
            }

            await _session.SaveFollowUpAsync(taskId, _message.Text, token);
            _message.Text = string.Empty;
            await RefreshAsync(token);
            Render();
        })));
    }

    /// <summary>Collects ordered answers and shows explicit live consent actions.</summary>
    /// <param name="detail">The revision being reviewed.</param>
    private void Questions(MobileDetail detail)
    {
        if (detail.Questions.Length == 0)
        {
            return;
        }

        _body.Children.Add(Label("YOUR REVIEW IS NEEDED", Size12, "#FBBF24"));
        var inputs = new List<Func<string>>();
        foreach (var question in detail.Questions)
        {
            _body.Children.Add(Card(question.Title, question.Text));
            inputs.Add(QuestionInput(question));
        }

        if (!_session.Online)
        {
            _body.Children.Add(Label("Reconnect to answer. Approvals are never queued.", Size14, "#FBBF24"));
            return;
        }

        var permission = Array.Exists(detail.Questions, static question => question.Permission);
        _body.Children.Add(Action(permission ? "Allow this request" : "Submit answers", permission ? PhoneAction.Allow : PhoneAction.Submit, () => Answer(detail, inputs, true)));
        if (permission)
        {
            _body.Children.Add(Action("Deny this request", PhoneAction.Deny, () => Answer(detail, inputs, false)));
        }
    }

    /// <summary>Creates the answer editor or permission placeholder for one question.</summary>
    /// <param name="question">The pending question.</param>
    /// <returns>A reader preserving the question's answer position.</returns>
    private Func<string> QuestionInput(MobileQuestion question)
    {
        if (question.Permission)
        {
            return static () => string.Empty;
        }

        if (question.Options.Length > 0)
        {
            var options = new ComboBox { ItemsSource = question.Options, PlaceholderText = "Choose an answer", MinHeight = Size52 };
            Avalonia.Automation.AutomationProperties.SetName(options, question.Title);
            _body.Children.Add(options);
            return () => options.SelectedItem as string ?? string.Empty;
        }

        var input = Input(question.Title, true);
        _body.Children.Add(input);
        return () => input.Text ?? string.Empty;
    }

    /// <summary>Submits the exact reviewed revision with ordered answers and consent.</summary>
    /// <param name="detail">The reviewed snapshot.</param>
    /// <param name="inputs">Readers in the original question order.</param>
    /// <param name="allow">Whether the user explicitly allowed the operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Answer(MobileDetail detail, List<Func<string>> inputs, bool allow) => Run(async token =>
    {
        if (!_session.Online)
        {
            _status.Text = "Reconnect before answering.";
            return;
        }

        var answers = new string[inputs.Count];
        for (var index = 0; index < answers.Length; index++)
        {
            answers[index] = inputs[index]();
            if (!allow || detail.Questions[index].Permission || !string.IsNullOrWhiteSpace(answers[index]))
            {
                continue;
            }

            _status.Text = "Answer each question before submitting.";
            return;
        }

        var reply = await _session.SendAsync(new("answer") { TaskId = detail.Task.TaskId, Revision = detail.Revision, Answers = answers, Allow = allow, }, token);
        if (!string.IsNullOrEmpty(reply.Error))
        {
            _status.Text = reply.Error;
            return;
        }

        await RefreshAsync(token);
    });

    /// <summary>Shows changed files and the task diff entry point.</summary>
    /// <param name="detail">The reviewed snapshot.</param>
    private void Files(MobileDetail detail)
    {
        _body.Children.Add(Label("FILES & CHANGES", Size12, Accent));
        _body.Children.Add(Action("View changes", PhoneAction.Changes, () => ReadFile("diff", string.Empty, detail)));
        foreach (var path in detail.Files)
        {
            _body.Children.Add(Action(path, PhoneAction.File, () => ReadFile("file", path, detail)));
        }
    }

    /// <summary>Displays a read-only file or diff returned by the paired desktop.</summary>
    /// <param name="action">The file or diff operation.</param>
    /// <param name="path">The desktop-advertised relative file path.</param>
    /// <param name="detail">The reviewed snapshot.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ReadFile(string action, string path, MobileDetail detail) => Run(async token =>
    {
        var reply = await _session.SendAsync(new(action) { TaskId = detail.Task.TaskId, Path = path, Revision = detail.Revision, }, token);
        if (!string.IsNullOrEmpty(reply.Error))
        {
            _status.Text = reply.Error;
            return;
        }

        _readingFile = true;
        _body.Children.Clear();
        _body.Children.Add(Action("Back to task", PhoneAction.Back, () =>
        {
            _readingFile = false;
            Render();
        }));
        _body.Children.Add(Label(action == "diff" ? "Changes" : path, Size23));
        _body.Children.Add(new TextBox
        {
            Text = reply.Text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = FontFamily.Parse("monospace"),
            FontSize = Size13,
            MinHeight = Size400,
        });
        _body.Children.Add(_status);
    });
}
