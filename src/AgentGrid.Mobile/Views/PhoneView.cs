// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace AgentGrid.Mobile.Views;

/// <summary>A touch-first companion with explicit, revision-bound approvals.</summary>
internal sealed partial class PhoneView : UserControl, IDisposable
{
    /// <summary>The accent color.</summary>
    private const string Accent = "#7DD3FC";

    /// <summary>The secondary text color.</summary>
    private const string Muted = "#AAB8CE";

    /// <summary>The paired connection and encrypted outbox.</summary>
    private readonly MobileSession _session;

    /// <summary>The bounded, vertically scrolling phone content.</summary>
    private readonly StackPanel _body = new() { Spacing = Size16, Margin = new(Size20, Size24, Size20, Size32), MaxWidth = Size640 };

    /// <summary>The persistent connection and outbox status.</summary>
    private readonly TextBlock _status = Label(string.Empty, Size13);

    /// <summary>The foreground polling cadence.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };

    /// <summary>The one-time desktop pairing ticket input.</summary>
    private readonly TextBox _ticket = Input("Paste pairing ticket", true);

    /// <summary>The friendly device name input.</summary>
    private readonly TextBox _name = Input("Device name", false);

    /// <summary>Pairing fields share one row on wide screens.</summary>
    private readonly Grid _pairFields = new() { RowDefinitions = new("Auto,Auto") };

    /// <summary>The retained follow-up draft input.</summary>
    private readonly TextBox _message = Input("What should happen next?", true);

    /// <summary>Unsent follow-ups kept in memory for this pairing only.</summary>
    private readonly Dictionary<Guid, string> _drafts = [];

    /// <summary>The current task's answer, updated without replacing question editors.</summary>
    private SelectableTextBlock? _answerText;

    /// <summary>The current visual attachment cancellation source.</summary>
    private CancellationTokenSource? _lifetime;

    /// <summary>The paired task currently being reviewed.</summary>
    private Guid _selected;

    /// <summary>Notification target awaiting an authenticated list refresh.</summary>
    private Guid _pendingTarget;

    /// <summary>A new tap arrived during an in-flight operation.</summary>
    private bool _navigationQueued;

    /// <summary>The last rendered session snapshot identity.</summary>
    private string _revision = string.Empty;

    /// <summary>The atomic gate preventing overlapping foreground actions.</summary>
    private int _busy;

    /// <summary>Whether the outbox discard awaits a second explicit tap.</summary>
    private bool _confirmDiscard;

    /// <summary>Whether credential deletion awaits a second explicit tap.</summary>
    private bool _confirmForget;

    /// <summary>Whether a file is being reviewed while background polling continues.</summary>
    private bool _readingFile;

    /// <summary>Initializes a new instance of the <see cref="PhoneView"/> class.</summary>
    /// <param name="session">The device's private pairing and offline queue.</param>
    internal PhoneView(MobileSession session)
    {
        _session = session;
        Background = Brush.Parse("#101827");
        Foreground = Brush.Parse("#F0F4FC");
        Content = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _ticket.MaxHeight = Size52 + Size24;
        _pairFields.Children.Add(_name);
        _pairFields.Children.Add(_ticket);
        _pairFields.SizeChanged += (_, args) => ArrangePairing(args.NewSize.Width);
        ArrangePairing(0);
        _timer.Tick += (_, _) => Run(RefreshAsync);
        AttachedToVisualTree += (_, _) => Start();
        DetachedFromVisualTree += (_, _) => Stop();
        Render();
    }

    /// <summary>Requests the platform's opt-in notification permission.</summary>
    internal event EventHandler? EnableAlertsRequested;

    /// <summary>Stops polling and releases the attachment lifetime.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Stop();

    /// <summary>Displays the native notification registration result.</summary>
    /// <param name="message">The platform result.</param>
    internal void AlertStatus(string message)
    {
        if (!_session.Paired)
        {
            ShowPairing();
            return;
        }

        _status.Text = message;
    }

    /// <summary>Opens a notification destination only if it belongs to the paired task list.</summary>
    /// <param name="taskId">The task requested by a native notification.</param>
    internal void OpenTask(Guid taskId)
    {
        if (!_session.Paired)
        {
            return;
        }

        _pendingTarget = taskId;
        if (Volatile.Read(ref _busy) != 0)
        {
            _navigationQueued = true;
            return;
        }

        Navigate();
    }

    /// <summary>Leave file review and refresh the latest requested destination.</summary>
    private void Navigate()
    {
        _readingFile = false;
        _revision = string.Empty;
        Run(RefreshAsync);
    }

    /// <summary>Starts foreground polling when attached.</summary>
    private void Start()
    {
        _lifetime = new();
        _timer.Start();
        Run(RefreshAsync);
    }

    /// <summary>Cancels in-flight work and stops detached polling.</summary>
    private void Stop()
    {
        _navigationQueued = false;
        _timer.Stop();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
    }

    /// <summary>Dispatches a guarded UI operation with visible failure reporting.</summary>
    /// <param name="action">The cancellable foreground operation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Run(Func<CancellationToken, Task> action) => _ = ExecuteAsync(action);

    /// <summary>Serializes UI operations and reports connection failures.</summary>
    /// <param name="action">The cancellable foreground operation.</param>
    /// <returns>The completed operation, including error reporting.</returns>
    private async Task ExecuteAsync(Func<CancellationToken, Task> action)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            return;
        }

        try
        {
            await action(_lifetime?.Token ?? CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Connection paused";
        }
        catch (System.Security.Authentication.AuthenticationException) when (!_session.Paired)
        {
            ShowPairing();
        }
        catch (Exception error)
        {
            _status.Text = error.Message;
        }
        finally
        {
            _ = Interlocked.Exchange(ref _busy, 0);
            if (_navigationQueued)
            {
                _navigationQueued = false;
                if (_pendingTarget != Guid.Empty && _session.Paired)
                {
                    Navigate();
                }
            }
        }
    }

    /// <summary>Refreshes the paired snapshot while preserving unchanged editors.</summary>
    /// <param name="token">The attachment lifetime.</param>
    /// <returns>The refreshed session snapshot.</returns>
    private async Task RefreshAsync(CancellationToken token)
    {
        if (!_session.Paired)
        {
            return;
        }

        if (_pendingTarget != Guid.Empty)
        {
            await ResolveTargetAsync(token);
        }

        await _session.RefreshAsync(_selected, token);
        token.ThrowIfCancellationRequested();
        _status.Text = $"{_session.Status} · {_session.Pending} pending";
        if (_answerText is not null && _session.Detail?.Task.TaskId == _selected)
        {
            _answerText.Text = AnswerText(_session.Detail.Answer);
        }

        var revision = $"{_selected}|{_session.Detail?.Task.TaskId}|{_session.Detail?.Revision}|{_session.Online}|{_session.Pending}|{string.Join(',', _session.Tasks)}";
        if (_revision == revision || _readingFile)
        {
            return;
        }

        _revision = revision;
        Render();
    }

    /// <summary>Resolves a notification that arrived before the latest task list.</summary>
    /// <param name="token">View lifetime.</param>
    /// <returns>Completion of the optional list refresh.</returns>
    private async Task ResolveTargetAsync(CancellationToken token)
    {
        var id = _pendingTarget;
        if (!Array.Exists(_session.Tasks, task => task.TaskId == id))
        {
            await _session.RefreshAsync(Guid.Empty, token);
        }

        if (_pendingTarget != id)
        {
            return;
        }

        if (Array.Exists(_session.Tasks, task => task.TaskId == id))
        {
            SelectTask(id);
            _pendingTarget = Guid.Empty;
        }
        else if (_session.Online)
        {
            _pendingTarget = Guid.Empty;
        }
    }

    /// <summary>Changes tasks without carrying the previous task's editor contents across.</summary>
    /// <param name="id">New task or the task list.</param>
    private void SelectTask(Guid id)
    {
        if (_selected == id)
        {
            return;
        }

        if (_selected != Guid.Empty && !string.IsNullOrEmpty(_message.Text))
        {
            _drafts[_selected] = _message.Text;
        }

        _selected = id;
        _message.Text = _drafts.Remove(id, out var draft) ? draft : string.Empty;
    }

    /// <summary>Removes sensitive controls, drafts and pending confirmations on loss of pairing.</summary>
    private void ShowPairing()
    {
        _confirmDiscard = false;
        _confirmForget = false;
        _drafts.Clear();
        _selected = Guid.Empty;
        _pendingTarget = Guid.Empty;
        _message.Text = string.Empty;
        _readingFile = false;
        _answerText = null;
        _revision = string.Empty;
        Render();
        _status.Text = _session.Status;
    }

    /// <summary>Rebuilds the current pairing, task list or review screen.</summary>
    private void Render()
    {
        _body.Children.Clear();
        _body.Children.Add(Label("AGENTGRID  /  COMPANION", Size12, Accent));
        _body.Children.Add(Label(_session.Paired ? "Your work, in view." : "Pair with your desktop", Size30));
        _status.Text = _session.Paired ? $"{_session.Status} · {_session.Pending} pending" : "In AgentGrid on your desktop, open Mobile devices and create a pairing ticket.";
        _body.Children.Add(_status);
        if (!_session.Paired)
        {
            Pairing();
            return;
        }

        _body.Children.Add(Action("Enable alerts", PhoneAction.Alerts, () => EnableAlertsRequested?.Invoke(this, EventArgs.Empty)));
        if (_selected == Guid.Empty)
        {
            Tasks();
        }
        else
        {
            Detail();
        }

        Device();
    }

    /// <summary>Keep the pairing action in reach without replacing focused editors on rotation.</summary>
    /// <param name="width">Space available for the two fields.</param>
    private void ArrangePairing(double width)
    {
        const int sideBySideWidth = 520;
        var wide = width >= sideBySideWidth;
        _pairFields.ColumnDefinitions = new(wide ? "2*,3*" : "*");
        Grid.SetColumn(_ticket, wide ? 1 : 0);
        Grid.SetRow(_ticket, wide ? 0 : 1);
        _ticket.Margin = wide ? new(Size12, 0, 0, 0) : new(0, Size16, 0, 0);
    }

    /// <summary>Shows explicit desktop pairing instructions and inputs.</summary>
    private void Pairing()
    {
        _body.Children.Add(_pairFields);
        _body.Children.Add(Action("Pair this device", PhoneAction.Pair, () => Run(async token =>
        {
            await _session.PairAsync(_ticket.Text ?? string.Empty, _name.Text ?? string.Empty, token);
            _ticket.Text = string.Empty;
            await RefreshAsync(token);
            Render();
        })));
        _body.Children.Add(Label("Pair only with a desktop you trust. Keep the ticket private.", Size14, Muted));
    }

    /// <summary>Shows shared tasks and their attention states.</summary>
    private void Tasks()
    {
        _body.Children.Add(Label("WORKSPACE", Size12, Accent));
        if (_session.Tasks.Length == 0)
        {
            _body.Children.Add(Card("All clear", "Tasks shared by your desktop will appear here."));
        }

        foreach (var task in _session.Tasks)
        {
            var text = $"{(task.NeedsAnswer ? "● NEEDS YOU" : task.Status.ToUpperInvariant())}\n{task.Title}";
            _body.Children.Add(Action(text, PhoneAction.Task, () => OpenTask(task.TaskId)));
        }

        _body.Children.Add(Action("Refresh tasks", PhoneAction.Refresh, () => Run(RefreshAsync)));
    }

    /// <summary>Shows the durable outbox and confirmed device cleanup actions.</summary>
    private void Device()
    {
        _body.Children.Add(Label($"OUTBOX · {_session.Pending} PENDING", Size12, Accent));
        _body.Children.Add(Label("Follow-ups stay on this device while offline and send when connected. Approvals always require a live connection.", Size13, Muted));
        _body.Children.Add(Action(_confirmDiscard ? "Confirm discard pending messages" : "Discard pending messages", PhoneAction.Discard, () =>
        {
            if (_confirmDiscard)
            {
                _session.DiscardPending();
            }

            _confirmDiscard = !_confirmDiscard;
            Render();
        }));
        _body.Children.Add(Action(_confirmForget ? "Confirm forget this desktop" : "Forget this desktop", PhoneAction.Forget, () =>
        {
            if (_confirmForget)
            {
                _session.Forget();
                ShowPairing();
                return;
            }

            _confirmForget = !_confirmForget;
            Render();
        }));
        if (_confirmDiscard || _confirmForget)
        {
            _body.Children.Add(Action("Cancel", PhoneAction.Cancel, () =>
            {
                _confirmDiscard = false;
                _confirmForget = false;
                Render();
            }));
        }
    }
}
