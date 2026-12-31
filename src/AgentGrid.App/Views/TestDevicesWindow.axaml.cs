// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace AgentGrid.App.Views;

/// <summary>Provides a consent-controlled live test-device workspace.</summary>
internal sealed partial class TestDevicesWindow : Window
{
    /// <summary>The starting device coordinate of the current gesture.</summary>
    private PixelPoint? _start;

    /// <summary>The starting screen coordinate used to distinguish a tap from a swipe.</summary>
    private Point _pressed;

    /// <summary>Screen orientation at the start of an interaction.</summary>
    private PixelSize _pixels;

    /// <summary>Monotonic pointer-down timestamp in milliseconds.</summary>
    private ulong _pressedAt;

    /// <summary>Window state to restore after leaving full screen.</summary>
    private WindowState _previousState;

    /// <summary>Initializes a new instance of the <see cref="TestDevicesWindow"/> class.</summary>
    /// <param name="model">The owned device session.</param>
    internal TestDevicesWindow(TestDevicesViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Setup.IsVisible = !model.Connected;
        _pixels = model.Frame?.PixelSize ?? default;
        model.PropertyChanged += OnSessionChanged;
        Workspace.SizeChanged += (_, _) => FitTools();
        Approval.SizeChanged += (_, _) => FitTools();
        Viewport.SizeChanged += (_, _) =>
        {
            _start = null;
            PlaceNotice();
        };
        Closed += OnClosed;
        Opened += async (_, _) =>
        {
            if (Model.ShowLocal)
            {
                await Model.DiscoverAsync();
            }
        };
    }

    /// <summary>Gets the owned device session.</summary>
    private TestDevicesViewModel Model => (TestDevicesViewModel)DataContext!;

    /// <summary>Compares the two possible uniform scales, including the space taken by the controls.</summary>
    /// <param name="available">Available workspace.</param>
    /// <param name="pixels">Actual frame dimensions.</param>
    /// <param name="rail">Toolbar thickness.</param>
    /// <returns>Whether the left edge provides at least as much room as the top.</returns>
    internal static bool UseSideRail(Size available, PixelSize pixels, double rail) =>
        pixels.Width > 0 && pixels.Height > 0
        && Math.Min((available.Width - rail) / pixels.Width, available.Height / pixels.Height)
        >= Math.Min(available.Width / pixels.Width, (available.Height - rail) / pixels.Height);

    /// <summary>Converts a displayed point into a physical device coordinate.</summary>
    /// <param name="point">Position in the control.</param>
    /// <param name="bounds">Actual image control size.</param>
    /// <param name="size">Physical dimensions of the current frame.</param>
    /// <returns>A point inside the device or null in unused margins.</returns>
    internal static PixelPoint? MapPixel(Point point, Size bounds, PixelSize size)
    {
        var scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
        if (scale <= 0)
        {
            return null;
        }

        const int halves = 2;
        var x = (point.X - ((bounds.Width - (size.Width * scale)) / halves)) / scale;
        var y = (point.Y - ((bounds.Height - (size.Height * scale)) / halves)) / scale;
        return x < 0 || y < 0 || x >= size.Width || y >= size.Height ? null : new PixelPoint((int)x, (int)y);
    }

    /// <summary>Returns an emulator preference to the originating draft.</summary>
    /// <param name="sender">Manual or automatic selection.</param>
    /// <param name="args">Click.</param>
    internal void OnDraftDevice(object? sender, RoutedEventArgs args)
    {
        if (Model.PickDraft(sender == AutoEmulator))
        {
            Close();
        }
    }

    /// <summary>Requests a recommendation without opening a device.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="args">Click.</param>
    internal async void OnAuto(object? sender, RoutedEventArgs args) => await Model.RecommendAsync();

    /// <summary>Shares only the selected target with the captured task.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="args">Click.</param>
    internal async void OnUseDevice(object? sender, RoutedEventArgs args) => await Model.UseForTaskAsync();

    /// <summary>Opens local platform configuration.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="args">Click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnConfigure(object? sender, RoutedEventArgs args) => Model.Configure(sender == ConfigureIos);

    /// <summary>Shows or hides the connection and approval settings.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal void OnSettings(object? sender, RoutedEventArgs args)
    {
        Setup.IsVisible = !Setup.IsVisible;
        FitTools();
    }

    /// <summary>Toggles full screen without changing the emulator orientation.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnFullScreen(object? sender, RoutedEventArgs args) => ToggleFullScreen();

    /// <summary>Sends the Android Back action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnBack(object? sender, RoutedEventArgs args) => await Model.InputAsync("back");

    /// <summary>Sends the Android Home action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnHome(object? sender, RoutedEventArgs args) => await Model.InputAsync("home");

    /// <summary>Sends the Android Recents action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnRecents(object? sender, RoutedEventArgs args) => await Model.InputAsync("recents");

    /// <summary>Refreshes the paired host list.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRefreshHosts(object? sender, RoutedEventArgs args) => Model.RefreshHosts();

    /// <summary>Discovers targets on the chosen host.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDiscover(object? sender, RoutedEventArgs args) => await Model.DiscoverAsync();

    /// <summary>Applies an explicit local device permission change.</summary>
    /// <param name="sender">The allow or revoke button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnLocalAccess(object? sender, RoutedEventArgs args) => await Model.SetLocalAccessAsync(sender == AllowLocalDevices);

    /// <summary>Connects to the selected target.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnConnect(object? sender, RoutedEventArgs args) => await Model.ConnectAsync();

    /// <summary>Disconnects and revokes device access.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDisconnect(object? sender, RoutedEventArgs args) => await Model.DisconnectAsync();

    /// <summary>Sets portrait orientation.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnPortrait(object? sender, RoutedEventArgs args) => await Model.InputAsync("portrait");

    /// <summary>Sets landscape orientation.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnLandscape(object? sender, RoutedEventArgs args) => await Model.InputAsync("landscape");

    /// <summary>Attaches the visible frame to the composer.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAttach(object? sender, RoutedEventArgs args) => Model.Attach();

    /// <summary>Grants temporary agent access.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnGrant(object? sender, RoutedEventArgs args)
    {
        CopyHint.Text = "Keep the key out of prompts and shared logs.";
        Model.Grant();
    }

    /// <summary>Immediately revokes agent access.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnStop(object? sender, RoutedEventArgs args) => Model.Stop();

    /// <summary>Approves exactly the pending request.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAllow(object? sender, RoutedEventArgs args) => Model.Decide(true);

    /// <summary>Denies the pending request.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnDeny(object? sender, RoutedEventArgs args) => Model.Decide(false);

    /// <summary>Copies the temporary credential only after an explicit action.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCopyCredential(object? sender, RoutedEventArgs args)
    {
        if (!Model.Granted || Clipboard is not { } clipboard)
        {
            CopyHint.Text = "Clipboard unavailable. Check the grant and try again.";
            return;
        }

        try
        {
            await clipboard.SetTextAsync(Model.Credential);
            CopyHint.Text = "Key copied. Set AGENTGRID_TEST_DEVICE privately on the chosen node, then clear the clipboard.";
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            CopyHint.Text = "Could not copy the key. Check clipboard access.";
        }
    }

    /// <summary>Begins a gesture only inside the rendered frame.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    internal void OnFramePressed(object? sender, PointerPressedEventArgs args)
    {
        if (!Model.Ready || !args.GetCurrentPoint(DeviceFrame).Properties.IsLeftButtonPressed || Map(args.GetPosition(DeviceFrame)) is not { } position)
        {
            return;
        }

        _pressedAt = args.Timestamp;
        _pressed = args.GetPosition(DeviceFrame);
        _start = position;
        args.Pointer.Capture(DeviceFrame);
        args.Handled = true;
    }

    /// <summary>Completes a tap or swipe in intrinsic frame pixels.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    internal async void OnFrameReleased(object? sender, PointerReleasedEventArgs args)
    {
        var start = _start;
        _start = null;
        args.Pointer.Capture(null);
        if (start is not { } first || !Model.Ready || Model.Pending || Map(args.GetPosition(DeviceFrame)) is not { } last)
        {
            return;
        }

        var distance = args.GetPosition(DeviceFrame) - _pressed;
        const int tapThreshold = 6;
        const int holdMilliseconds = 500;
        var gesture = Model.Android && args.Timestamp >= _pressedAt + holdMilliseconds ? "hold" : "tap";
        var command = Math.Sqrt((distance.X * distance.X) + (distance.Y * distance.Y)) < tapThreshold
            ? string.Create(CultureInfo.InvariantCulture, $"{gesture} {first.X} {first.Y}")
            : string.Create(CultureInfo.InvariantCulture, $"swipe {first.X} {first.Y} {last.X} {last.Y}");
        args.Handled = true;
        await Model.InputAsync(command);
    }

    /// <summary>Discards interrupted gestures.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnFrameCaptureLost(object? sender, PointerCaptureLostEventArgs args) => _start = null;

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Model.Pending && e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = DenyRequest.Focus(NavigationMethod.Tab);
            return;
        }

        if (Model.Connected && (e.Key == Key.F11 || (e.Key == Key.Escape && WindowState == WindowState.FullScreen)))
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    /// <summary>Shows the setup panel when disconnected and fits controls around the live pixels.</summary>
    /// <param name="sender">Device session.</param>
    /// <param name="args">Changed property.</param>
    private void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Model.Connected))
        {
            Setup.IsVisible = !Model.Connected;
            if (!Model.Connected && WindowState == WindowState.FullScreen)
            {
                ToggleFullScreen();
            }
        }

        if (args.PropertyName is nameof(Model.Status) or nameof(Model.Connected))
        {
            Title = Model.Connected ? $"{Model.Target} · {Model.Status}" : "Test devices";
        }

        UpdateLayoutFor(args.PropertyName);
    }

    /// <summary>Updates placement on orientation and session changes only.</summary>
    /// <param name="property">Changed property.</param>
    private void UpdateLayoutFor(string? property)
    {
        if (property == nameof(Model.Frame) && _pixels != Model.Frame?.PixelSize)
        {
            _pixels = Model.Frame?.PixelSize ?? default;
            FitTools();
            PlaceNotice();
        }

        if (property is nameof(Model.Connected) or nameof(Model.Pending))
        {
            FitTools();
        }
    }

    /// <summary>Places controls along the edge that preserves the most live pixels.</summary>
    private void FitTools()
    {
        _start = null;
        const int rail = 44;
        var approval = Model.Pending ? Approval.Bounds.Height : 0;
        var available = new Size(Workspace.Bounds.Width, Math.Max(0, Workspace.Bounds.Height - approval));
        var side = UseSideRail(Setup.IsVisible ? FitSetup(available, rail) : available, _pixels, rail);
        DockPanel.SetDock(ToolRail, side ? Dock.Left : Dock.Top);
        Tools.Orientation = side ? Orientation.Vertical : Orientation.Horizontal;
    }

    /// <summary>Reserves room for settings without squeezing a narrow live preview.</summary>
    /// <param name="available">Workspace excluding pending approvals.</param>
    /// <param name="rail">Toolbar thickness.</param>
    /// <returns>Remaining space for the device and toolbar.</returns>
    private Size FitSetup(Size available, double rail)
    {
        const int panel = 326;
        const int halves = 2;
        const double panelFraction = 0.4;
        var narrow = available.Width < halves * (panel + rail);
        if (narrow && Model.Connected)
        {
            DockPanel.SetDock(Setup, Dock.Top);
            Setup.Width = double.NaN;
            Setup.Height = available.Height * panelFraction;
            return new(available.Width, available.Height - Setup.Height);
        }

        DockPanel.SetDock(Setup, Dock.Left);
        Setup.Width = narrow ? available.Width : panel;
        Setup.Height = double.NaN;
        return new(available.Width - Setup.Width, available.Height);
    }

    /// <summary>Uses spare space beside the device for rotation feedback when available.</summary>
    private void PlaceNotice()
    {
        const int minimum = 210;
        const int maximum = 440;
        const int margins = 24;
        const int sides = 2;
        var size = Viewport.Bounds.Size;
        var width = _pixels.Height > 0 ? size.Height * _pixels.Width / _pixels.Height : size.Width;
        var gap = ((size.Width - width) / sides) - margins;
        var beside = gap >= minimum;
        RotationHint.MaxWidth = beside ? Math.Min(maximum, gap) : maximum;
        RotationHint.HorizontalAlignment = beside ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        RotationHint.VerticalAlignment = beside ? VerticalAlignment.Center : VerticalAlignment.Bottom;
    }

    /// <summary>Restores the previous size or maximizes available space.</summary>
    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _previousState;
            return;
        }

        _previousState = WindowState;
        Setup.IsVisible = false;
        WindowState = WindowState.FullScreen;
    }

    /// <summary>Maps a point through the uniform image letterboxing.</summary>
    /// <param name="point">The point relative to the image control.</param>
    /// <returns>The intrinsic pixel coordinate, or null for the margins.</returns>
    private PixelPoint? Map(Point point) =>
        Model.Frame is { } frame && frame.PixelSize.Width > 0 && frame.PixelSize.Height > 0
            ? MapPixel(point, DeviceFrame.Bounds.Size, frame.PixelSize)
            : null;

    /// <summary>Disposes the owned session when its workspace closes.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    private async void OnClosed(object? sender, EventArgs args)
    {
        _start = null;
        Model.PropertyChanged -= OnSessionChanged;
        await Model.DisposeAsync();
    }
}
