// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mobile;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Manages mobile listener consent, pairing and revocation.</summary>
internal sealed partial class MobileWindow : Window
{
    /// <summary>The Master-owned listener.</summary>
    private readonly MobileHost _host;

    /// <summary>Refreshes the countdown and hides consumed tickets.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Whether the window has closed.</summary>
    private bool _closed;

    /// <summary>The modeless test-device workspace owned by this window.</summary>
    private TestDevicesWindow? _testDevices;

    /// <summary>Initializes a new instance of the <see cref="MobileWindow"/> class.</summary>
    /// <param name="host">The Master-owned listener.</param>
    internal MobileWindow(MobileHost host)
    {
        InitializeComponent();
        _host = host;
        DataContext = new MobileAccessViewModel(host);
        _timer.Tick += OnTick;
        Opened += (_, _) =>
        {
            _host.Changed += OnChanged;
            _timer.Start();
            Model.Refresh();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _host.Changed -= OnChanged;
            _timer.Stop();
            _timer.Tick -= OnTick;
            Model.Cancel();
            _testDevices?.Close();
        };
    }

    /// <summary>Gets the window editor.</summary>
    private MobileAccessViewModel Model => (MobileAccessViewModel)DataContext!;

    /// <summary>Opens or activates the connected test-device workspace.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal void OnTestDevices(object? sender, RoutedEventArgs args)
    {
        if (_testDevices is { } existing)
        {
            existing.Activate();
            return;
        }

        if (Owner?.DataContext is not MainViewModel main)
        {
            return;
        }

        var window = new TestDevicesWindow(new TestDevicesViewModel(main.OnlineNodes(), main.Composer.AddPreview));
        _testDevices = window;
        window.Closed += (_, _) => _testDevices = null;
        window.Show(this);
    }

    /// <summary>Enables the listener.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnStart(object? sender, RoutedEventArgs args) => Model.Start();

    /// <summary>Stops the listener.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnStop(object? sender, RoutedEventArgs args) => await Model.StopAsync();

    /// <summary>Offers a pairing ticket.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnOffer(object? sender, RoutedEventArgs args) => Model.Offer();

    /// <summary>Cancels the pairing ticket.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancel(object? sender, RoutedEventArgs args) => Model.Cancel();

    /// <summary>Revokes the selected device.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRevoke(object? sender, RoutedEventArgs args) => Model.Revoke();

    /// <summary>Copies a live ticket only after an explicit action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCopy(object? sender, RoutedEventArgs args)
    {
        Model.Refresh();
        if (!Model.HasTicket)
        {
            return;
        }

        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(Model.Ticket);
            Model.ReportCopy(true);
        }
        else
        {
            Model.ReportCopy(false);
        }
    }

    /// <summary>Discards queued updates after the window closes.</summary>
    /// <param name="state">Window to refresh.</param>
    private static void RefreshWindow(object? state)
    {
        var window = (MobileWindow)state!;
        if (!window._closed)
        {
            window.Model.Refresh();
        }
    }

    /// <summary>Dispatches background listener changes onto the UI thread.</summary>
    /// <param name="sender">Listener.</param>
    /// <param name="args">Change event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChanged(object? sender, EventArgs args) => Dispatcher.UIThread.Post(RefreshWindow, this);

    /// <summary>Refreshes the ticket expiry.</summary>
    /// <param name="sender">Timer.</param>
    /// <param name="args">Tick event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnTick(object? sender, EventArgs args) => Model.Refresh();
}
