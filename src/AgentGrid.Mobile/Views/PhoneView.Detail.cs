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
    /// <summary>Resumes a tap after a background refresh releases the session.</summary>
    private Action? _resumeSend;

    /// <summary>Reuses the delivery key when retrying an unconfirmed live message.</summary>
    private MobileRequest? _retry;

    /// <summary>Gets whether follow-ups are available or the Master predates grant reporting.</summary>
    private bool CanFollowUp => _session.Grants?.MayQueue != false;

    /// <summary>Shows the selected task answer, questions, changes and follow-up.</summary>
    private void Detail()
    {
        var detail = _session.Detail;
        var current = detail?.Task.TaskId == _selected ? detail.Task : Array.Find(_session.Tasks, item => item.TaskId == _selected);
        _composer.IsVisible = current is not null && !_filesOpen && CanFollowUp;
        TaskHeader(current, detail?.Task.TaskId == _selected);
        if (detail is null || detail.Task.TaskId != _selected)
        {
            ShowCachedTask(current);
            return;
        }

        if (_filesOpen)
        {
            Files(detail);
            return;
        }

        Questions(detail);
        BeginConversation(detail);
        _answerText = new() { TextWrapping = TextWrapping.Wrap, FontSize = Size16, Foreground = Brush.Parse("#F0F4FC") };
        UpdateAnswer(detail.Answer);
        _body.Children.Add(_answerText);
    }

    /// <summary>Shows the available offline actions until the task loads.</summary>
    /// <param name="current">Cached summary if present.</param>
    private void ShowCachedTask(MobileTask? current)
    {
        if (current is null)
        {
            _body.Children.Add(Card("Loading task", "Reconnect to your desktop to see the latest work."));
            return;
        }

        var notice = _composer.IsVisible
            ? "Reconnect to load the latest answer, requests and changes. You can queue a follow-up for this cached task."
            : "Reconnect to load the latest answer and requests.";
        _body.Children.Add(Label(notice, Size14, Muted));
    }

    /// <summary>Sends live unless the user explicitly selected the clock.</summary>
    /// <param name="queue">Whether to save for delivery through the outbox.</param>
    private void SendFollowUp(bool queue)
    {
        var taskId = _selected;
        var draft = _message.Text;
        if (string.IsNullOrWhiteSpace(draft))
        {
            _status.Text = "Write a follow-up first.";
            return;
        }

        if (_cancelPoll is { } cancel)
        {
            var device = _session.DeviceId;
            _resumeSend ??= () =>
            {
                if (_session.DeviceId == device && _selected == taskId && _message.Text == draft && _composer.IsVisible)
                {
                    SendFollowUp(queue);
                }
            };
            cancel();
            return;
        }

        if (taskId != Guid.Empty)
        {
            Run(token => DeliverAsync(taskId, draft, queue, token));
        }
    }

    /// <summary>Clears only the acknowledged draft on its original task.</summary>
    /// <param name="taskId">Original task.</param>
    /// <param name="draft">Submitted text.</param>
    /// <param name="queue">Whether to use durable delivery.</param>
    /// <param name="token">View lifetime.</param>
    /// <returns>The submission and refresh.</returns>
    private async Task DeliverAsync(Guid taskId, string draft, bool queue, CancellationToken token)
    {
        var device = _session.DeviceId;
        _status.Text = queue ? "Saving follow-up…" : "Sending now…";
        var result = "Follow-up queued.";
        if (queue)
        {
            await _session.SaveFollowUpAsync(taskId, draft, token);
        }
        else
        {
            if (_retry?.TaskId != taskId || _retry.Text != draft)
            {
                _retry = new("steer") { TaskId = taskId, OrderId = Guid.NewGuid(), Text = draft };
            }

            try
            {
                var reply = await _session.SendAsync(_retry, token);
                result = string.IsNullOrWhiteSpace(reply.Text) ? "Sent." : reply.Text;
            }
            catch (IOException)
            {
                _status.Text = "Delivery unconfirmed. Check the task before retrying. Nothing was queued.";
                return;
            }
        }

        if (device != _session.DeviceId)
        {
            return;
        }

        _retry = null;
        ClearSubmittedDraft(device, taskId, draft);
        await RefreshAsync(token);
        if (_selected == taskId && _session.Online)
        {
            _status.Text = result;
        }
    }

    /// <summary>Preserves edits made while the network was busy.</summary>
    /// <param name="device">Original pairing.</param>
    /// <param name="taskId">Original conversation.</param>
    /// <param name="draft">Acknowledged text.</param>
    private void ClearSubmittedDraft(string device, Guid taskId, string draft)
    {
        if (_selected == taskId && _message.Text == draft)
        {
            _message.Text = string.Empty;
        }
        else if (_drafts.TryGetValue((device, taskId), out var saved) && saved == draft)
        {
            _ = _drafts.Remove((device, taskId));
        }
    }

    /// <summary>Collects ordered answers and shows explicit live consent actions.</summary>
    /// <param name="detail">The revision being reviewed.</param>
    private void Questions(MobileDetail detail)
    {
        if (detail.Questions.Length == 0)
        {
            return;
        }

        var canAnswer = _session.Grants is not { MayAnswer: false };
        _body.Children.Add(Label(canAnswer ? "YOUR REVIEW IS NEEDED" : "ANSWER ON THE MASTER", Size12, "#FBBF24"));
        var inputs = new List<Func<string>>();
        foreach (var question in detail.Questions)
        {
            _body.Children.Add(Card(question.Title, question.Text));
            if (canAnswer)
            {
                inputs.Add(QuestionInput(question));
            }
        }

        if (!canAnswer)
        {
            return;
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

        if (_selected != detail.Task.TaskId || !_filesOpen)
        {
            return;
        }

        _readingFile = true;
        _body.Children.Clear();
        _body.Children.Add(Action("Back to files", PhoneAction.Back, () =>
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
        _scroll.ScrollToHome();
    });
}
