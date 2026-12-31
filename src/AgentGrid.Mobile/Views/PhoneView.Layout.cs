// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AgentGrid.Mobile.Views;

/// <summary>Fixed task navigation and composer surrounding a scrollable reading area.</summary>
internal sealed partial class PhoneView
{
    /// <summary>Available phone viewport.</summary>
    private readonly Grid _layout = new() { RowDefinitions = new("Auto,*,Auto") };

    /// <summary>Task navigation and connection status.</summary>
    private readonly StackPanel _top = new() { MaxWidth = Size640 };

    /// <summary>Scrolls only the active page.</summary>
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    /// <summary>Retains the same editor and focus across detail refreshes.</summary>
    private readonly Border _composer = new() { Background = Brush.Parse("#1F3049"), CornerRadius = new(Size24), Margin = new(Size12, 0, Size12, Size12), MaxWidth = Size640 };

    /// <summary>Whether the user is managing alerts and local data.</summary>
    private bool _settingsOpen;

    /// <summary>Whether the task is showing its files.</summary>
    private bool _filesOpen;

    /// <summary>Last formatted source for the current answer control.</summary>
    private string? _formatted;

    /// <summary>Shows just the action icon while retaining its tooltip and accessible name.</summary>
    /// <param name="name">Spoken action.</param>
    /// <param name="kind">Action symbol.</param>
    /// <param name="tap">Tap handler.</param>
    /// <returns>A touch-sized shortcut.</returns>
    private static Button Icon(string name, PhoneAction kind, Action tap)
    {
        var button = Action(name, kind, tap);
        var grid = (Grid)button.Content!;
        grid.Children[1].IsVisible = false;
        grid.ColumnDefinitions = new("*,Auto");
        button.Width = Size52;
        button.Padding = new(0);
        button.Background = Brushes.Transparent;
        button.CornerRadius = new(Size24);
        return button;
    }

    /// <summary>Builds persistent controls once so draft edits survive task updates.</summary>
    private void BuildLayout()
    {
        _scroll.Content = _body;
        AttachConversationScrolling();
        Grid.SetRow(_scroll, 1);
        Grid.SetRow(_composer, _layout.RowDefinitions.Count - 1);
        _layout.Children.Add(_top);
        _layout.Children.Add(_scroll);
        _layout.Children.Add(_composer);
        _message.PlaceholderForeground = Brush.Parse(Muted);
        _message.FontSize = Size16;
        _message.MaxHeight = Size52 + Size52;
        _message.Padding = new(Size16, Size12);
        _message.BorderThickness = new(0);
        _message.Background = Brushes.Transparent;
        _message.CornerRadius = new(Size24);
        _message.VerticalContentAlignment = VerticalAlignment.Center;
        ScrollViewer.SetVerticalScrollBarVisibility(_message, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var queue = Icon("Queue follow-up", PhoneAction.Queue, () => SendFollowUp(true));
        queue.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(queue, 1);
        var send = Icon("Send now", PhoneAction.Send, () => SendFollowUp(false));
        send.VerticalAlignment = VerticalAlignment.Bottom;
        send.Background = Brush.Parse("#114C6A");
        var row = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children = { _message, queue, send } };
        Grid.SetColumn(send, row.ColumnDefinitions.Count - 1);
        _composer.Child = row;
    }

    /// <summary>Shows task identity without moving navigation as the answer grows.</summary>
    /// <param name="task">Current task summary.</param>
    /// <param name="available">Whether file details are loaded.</param>
    private void TaskHeader(MobileTask? task, bool available)
    {
        _body.Margin = new(Size20, Size12);
        var bar = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto") };
        bar.Children.Add(Icon(_filesOpen ? "Back to conversation" : "All tasks", PhoneAction.Back, () =>
        {
            if (_filesOpen)
            {
                _filesOpen = false;
                _readingFile = false;
            }
            else
            {
                SelectTask(Guid.Empty);
            }

            _scroll.ScrollToHome();
            Render();
            if (_selected == Guid.Empty)
            {
                Run(RefreshAsync);
            }
        }));
        var title = Label(task?.Title ?? "Task", Size16);
        title.FontWeight = FontWeight.SemiBold;
        title.MaxLines = 1;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var state = Label(_filesOpen ? "Files and changes" : task?.Status ?? "Loading…", Size13, Accent);
        state.MaxLines = 1;
        state.TextTrimming = TextTrimming.CharacterEllipsis;
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, state } };
        Grid.SetColumn(identity, 1);
        bar.Children.Add(identity);
        if (available && !_filesOpen)
        {
            AddConversationNavigation(bar);
            AddFilesButton(bar);
        }

        _top.Children.Add(bar);
        AddConnectionStatus();
    }

    /// <summary>Offers workspace browsing to paired reviewers.</summary>
    /// <param name="bar">Task toolbar.</param>
    private void AddFilesButton(Grid bar)
    {
        if (_session.Grants is { MayReview: false })
        {
            return;
        }

        var files = Icon("Files and changes", PhoneAction.Changes, () =>
        {
            _filesOpen = true;
            _scroll.ScrollToHome();
            Render();
            Run(RefreshAsync);
        });
        Grid.SetColumn(files, bar.ColumnDefinitions.Count - 1);
        bar.Children.Add(files);
    }

    /// <summary>Explains the connection and any restriction on follow-ups.</summary>
    private void AddConnectionStatus()
    {
        _status.Margin = new(Size20, 0);
        _status.Foreground = Brush.Parse(Muted);
        _status.Text = $"{_session.Status} · {_session.Pending} pending";
        _top.Children.Add(_status);
        if (_filesOpen || CanFollowUp)
        {
            return;
        }

        var notice = Label("Follow-ups off · See Device settings", Size13, Muted);
        notice.Margin = new(Size20, 0);
        _top.Children.Add(notice);
    }

    /// <summary>Explains the scope of the selected registration without exposing credentials.</summary>
    private void ShowAccess()
    {
        if (_session.Grants is not { } grants)
        {
            _body.Children.Add(Card("Device access", "Check Mobile devices on the Master for this phone’s permissions."));
            return;
        }

        var access = new List<string> { "Read tasks" };
        if (grants.MayReview)
        {
            access.Add("Review files");
        }

        if (grants.MayAnswer)
        {
            access.Add("Answer requests");
        }

        if (grants.MayQueue)
        {
            access.Add("Steer and queue");
        }

        if (grants.Alerts)
        {
            access.Add("Receive alerts");
        }

        _body.Children.Add(Card("Device access", string.Join(" · ", access)));
        _body.Children.Add(Label("To change access, open Mobile devices on the Master, revoke this phone and pair again with the permissions you need.", Size14, Muted));
    }

    /// <summary>Switches between the workspace and its device settings.</summary>
    private void ToggleSettings()
    {
        _confirmForget = false;
        _confirmDiscard = false;
        _settingsOpen = !_settingsOpen;
        _scroll.ScrollToHome();
        Render();
    }

    /// <summary>Preserves selection while polling unchanged text.</summary>
    /// <param name="answer">The answer shared by the Master.</param>
    private void UpdateAnswer(string answer)
    {
        var text = AnswerText(answer);
        if (_answerText is null || _formatted == text)
        {
            return;
        }

        _formatted = text;
        FormatAnswer(_answerText, text);
        FollowConversation();
    }
}
