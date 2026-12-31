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

    /// <summary>Native camera access invoked only from the scan button.</summary>
    private readonly Func<Task<string?>>? _scan;

    /// <summary>Android's app-private configuration folder.</summary>
    private readonly string? _androidFolder;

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

    /// <summary>In-memory drafts separated by registration and task.</summary>
    private readonly Dictionary<(string Device, Guid Task), string> _drafts = [];

    /// <summary>The current task's answer, updated without replacing question editors.</summary>
    private SelectableTextBlock? _answerText;

    /// <summary>The current visual attachment cancellation source.</summary>
    private CancellationTokenSource? _lifetime;

    /// <summary>Allows leaving an unreachable Master during background polling.</summary>
    private Action? _cancelPoll;

    /// <summary>The paired task currently being reviewed.</summary>
    private Guid _selected;

    /// <summary>Notification target awaiting an authenticated list refresh.</summary>
    private Guid _pendingTarget;

    /// <summary>A new tap arrived during an in-flight operation.</summary>
    private bool _navigationQueued;

    /// <summary>A Master picker toggle awaiting the current UI operation.</summary>
    private bool _masterPickerQueued;

    /// <summary>The last rendered session snapshot identity.</summary>
    private (Guid Task, MobileTask[]? Tasks, MobileDetail? Detail, bool Online, int Pending, MobileGrants? Grants) _revision;

    /// <summary>The atomic gate preventing overlapping foreground actions.</summary>
    private int _busy;

    /// <summary>Whether the outbox discard awaits a second explicit tap.</summary>
    private bool _confirmDiscard;

    /// <summary>Whether credential deletion awaits a second explicit tap.</summary>
    private bool _confirmForget;

    /// <summary>Whether a file is being reviewed while background polling continues.</summary>
    private bool _readingFile;

    /// <summary>Whether the user is pairing a second Master.</summary>
    private bool _addingMaster;

    /// <summary>Whether to show the list of saved Masters.</summary>
    private bool _choosingMaster;

    /// <summary>Private QR payload pending user confirmation.</summary>
    private string? _scanned;

    /// <summary>Initializes a new instance of the <see cref="PhoneView"/> class.</summary>
    /// <param name="session">The device's private pairing and offline queue.</param>
    /// <param name="scan">Optional camera adapter.</param>
    /// <param name="androidFolder">Private phone directory for optional Android alert setup.</param>
    internal PhoneView(MobileSession session, Func<Task<string?>>? scan = null, string? androidFolder = null)
    {
        _session = session;
        _androidFolder = androidFolder;
        _scan = scan;
        Background = Brush.Parse("#101827");
        Foreground = Brush.Parse("#F0F4FC");
        Content = new ThemeVariantScope { RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark, Child = _layout };
        BuildLayout();
        _ticket.MaxHeight = Size52 + Size24;
        _pairFields.Children.Add(_name);
        _pairFields.Children.Add(_ticket);
        _pairFields.SizeChanged += (_, args) => ArrangePairing(args.NewSize.Width);
        ArrangePairing(0);
        _timer.Tick += (_, _) => Run(PollAsync);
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

        _alertMessage = message;
        _alertNotice.Text = message;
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
        _filesOpen = false;
        _settingsOpen = false;
        _revision = default;
        Run(RefreshAsync);
    }

    /// <summary>Starts foreground polling when attached.</summary>
    private void Start()
    {
        AttachKeyboard();
        _lifetime = new();
        _timer.Start();
        Run(PollAsync);
    }

    /// <summary>Cancels in-flight work and stops detached polling.</summary>
    private void Stop()
    {
        _resumeSend = null;
        _navigationQueued = false;
        _masterPickerQueued = false;
        DetachKeyboard();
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

        var device = _session.DeviceId;
        try
        {
            await action(_lifetime?.Token ?? CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Connection paused";
        }
        catch (System.Security.Authentication.AuthenticationException) when (device != _session.DeviceId)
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
            var resume = _resumeSend;
            _resumeSend = null;
            if (_navigationQueued)
            {
                _navigationQueued = false;
                if (_pendingTarget != Guid.Empty && _session.Paired)
                {
                    Navigate();
                }
            }

            if (_masterPickerQueued)
            {
                _masterPickerQueued = false;
                if (_session.Paired)
                {
                    ToggleMasterPicker();
                }
            }

            resume?.Invoke();
        }
    }

    /// <summary>Stops waiting on a slow network when the user opens the Master picker.</summary>
    /// <param name="token">The view lifetime.</param>
    /// <returns>The foreground poll.</returns>
    private async Task PollAsync(CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        _cancelPoll = stop.Cancel;
        try
        {
            await RefreshAsync(stop.Token);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            _cancelPoll = null;
        }
    }

    /// <summary>Gets whether the foreground should refresh the current Master.</summary>
    /// <returns>Whether a paired workspace is visible.</returns>
    private bool CanRefresh() => _session.Paired && !_addingMaster && !_choosingMaster;

    /// <summary>Refreshes the paired snapshot while preserving unchanged editors.</summary>
    /// <param name="token">The attachment lifetime.</param>
    /// <returns>The refreshed session snapshot.</returns>
    private async Task RefreshAsync(CancellationToken token)
    {
        if (!CanRefresh())
        {
            return;
        }

        if (_pendingTarget != Guid.Empty)
        {
            await ResolveTargetAsync(token);
        }

        await _session.RefreshAsync(_selected, !_filesOpen && _session.Detail?.Task.TaskId == _selected, token);
        token.ThrowIfCancellationRequested();
        _status.Text = $"{_session.Status} · {_session.Pending} pending";
        var revision = (_selected, _session.Tasks, _session.Detail, _session.Online, _session.Pending, _session.Grants);
        if (_revision == revision || _readingFile || _settingsOpen)
        {
            return;
        }

        _revision = revision;
        if (UpdateConversation())
        {
            return;
        }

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
            _drafts[(_session.DeviceId, _selected)] = _message.Text;
        }

        _filesOpen = false;
        _settingsOpen = false;
        _scroll.ScrollToHome();
        _selected = id;
        _message.Text = _drafts.Remove((_session.DeviceId, id), out var draft) ? draft : string.Empty;
        _retry = null;
    }

    /// <summary>Removes sensitive controls, drafts and pending confirmations on loss of pairing.</summary>
    private void ShowPairing()
    {
        _settingsOpen = false;
        _filesOpen = false;
        _alertMessage = string.Empty;
        _addingMaster = false;
        _choosingMaster = false;
        _scanned = null;
        _ticket.Text = string.Empty;
        _confirmDiscard = false;
        _confirmForget = false;
        var saved = _session.Masters;
        foreach (var key in _drafts.Keys)
        {
            if (!Array.Exists(saved, master => master.DeviceId == key.Device))
            {
                _ = _drafts.Remove(key);
            }
        }

        _selected = Guid.Empty;
        _retry = null;
        _pendingTarget = Guid.Empty;
        _message.Text = string.Empty;
        _readingFile = false;
        _answerText = null;
        _revision = default;
        Render();
        _status.Text = _session.Status;
    }

    /// <summary>Rebuilds the current pairing, task list or review screen.</summary>
    private void Render()
    {
        _renderedDetail = null;
        _body.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        _body.Children.Clear();
        _top.Children.Clear();
        _formatted = null;
        _status.Margin = new(0);
        _status.Foreground = Foreground;
        _answerText = null;
        _body.Margin = new(Size20, Size24, Size20, Size32);
        if (_session.Paired && !_addingMaster && !_choosingMaster && _selected != Guid.Empty)
        {
            Detail();
            return;
        }

        _composer.IsVisible = false;
        _body.Children.Add(Label("AGENTGRID  /  COMPANION", Size12, Accent));
        if (!_session.Paired || _addingMaster)
        {
            _body.Children.Add(Label("Pair with your desktop", Size30));
            _status.Text = "Connect both devices to the same Tailscale network or trusted Wi-Fi. On the Master, open Mobile devices to create a ticket.";
            _body.Children.Add(_status);
            Pairing();
            return;
        }

        if (MasterSelector())
        {
            return;
        }

        if (_settingsOpen)
        {
            _body.Children.Add(Action("Back to tasks", PhoneAction.Back, ToggleSettings));
            ShowAccess();
            Notifications();
            Device();
            return;
        }

        _body.Children.Add(Action("Device settings", PhoneAction.Settings, ToggleSettings));
        Tasks();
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
        if (_scan is not null)
        {
            _body.Children.Add(Action("Scan QR code", PhoneAction.Scan, () => Run(ScanAsync)));
        }

        _ticket.IsVisible = _scanned is null;
        _body.Children.Add(_pairFields);
        _body.Children.Add(Action("Pair this device", PhoneAction.Pair, () => Run(PairAsync)));
        if (_addingMaster || _scanned is not null)
        {
            _body.Children.Add(Action("Cancel", PhoneAction.Cancel, CancelPairing));
        }

        NetworkGuide();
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

    /// <summary>Shows delivery guidance and pending messages for this pairing.</summary>
    private void Outbox()
    {
        if (!CanFollowUp && _session.Pending == 0)
        {
            return;
        }

        _body.Children.Add(Label($"OUTBOX · {_session.Pending} PENDING", Size12, Accent));
        var help = CanFollowUp
            ? "The paper plane steers now. The clock queues for later, even offline. Only queued messages retry automatically. Approvals require a connection."
            : "This phone cannot send pending messages. Check the Master before discarding them.";
        _body.Children.Add(Label(help, Size13, Muted));
        if (_session.Pending == 0)
        {
            return;
        }

        _body.Children.Add(Action(_confirmDiscard ? "Confirm discard pending messages" : "Discard pending messages", PhoneAction.Discard, () =>
        {
            if (_confirmDiscard)
            {
                _session.DiscardPending();
            }

            _confirmDiscard = !_confirmDiscard;
            Render();
        }));
    }

    /// <summary>Shows the durable outbox and confirmed device cleanup actions.</summary>
    private void Device()
    {
        Outbox();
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
