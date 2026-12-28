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

namespace AgentGrid.App.Views;

/// <summary>Provides a consent-controlled live test-device workspace.</summary>
internal sealed partial class TestDevicesWindow : Window
{
    /// <summary>The starting device coordinate of the current gesture.</summary>
    private PixelPoint? _start;

    /// <summary>The starting screen coordinate used to distinguish a tap from a swipe.</summary>
    private Point _pressed;

    /// <summary>Initializes a new instance of the <see cref="TestDevicesWindow"/> class.</summary>
    /// <param name="model">The owned device session.</param>
    internal TestDevicesWindow(TestDevicesViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Closed += OnClosed;
    }

    /// <summary>Gets the owned device session.</summary>
    private TestDevicesViewModel Model => (TestDevicesViewModel)DataContext!;

    /// <summary>Discovers targets on the chosen host.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDiscover(object? sender, RoutedEventArgs args) => await Model.DiscoverAsync();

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
        var command = Math.Sqrt((distance.X * distance.X) + (distance.Y * distance.Y)) < tapThreshold
            ? string.Create(CultureInfo.InvariantCulture, $"tap {first.X} {first.Y}")
            : string.Create(CultureInfo.InvariantCulture, $"swipe {first.X} {first.Y} {last.X} {last.Y}");
        args.Handled = true;
        await Model.InputAsync(command);
    }

    /// <summary>Discards interrupted gestures.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnFrameCaptureLost(object? sender, PointerCaptureLostEventArgs args) => _start = null;

    /// <summary>Maps a point through the uniform image letterboxing.</summary>
    /// <param name="point">The point relative to the image control.</param>
    /// <returns>The intrinsic pixel coordinate, or null for the margins.</returns>
    private PixelPoint? Map(Point point)
    {
        if (Model.Frame is not { } frame || frame.PixelSize.Width <= 0 || frame.PixelSize.Height <= 0)
        {
            return null;
        }

        var size = frame.PixelSize;
        var scale = Math.Min(DeviceFrame.Bounds.Width / size.Width, DeviceFrame.Bounds.Height / size.Height);
        if (scale <= 0)
        {
            return null;
        }

        const int halves = 2;
        var x = (point.X - ((DeviceFrame.Bounds.Width - (size.Width * scale)) / halves)) / scale;
        var y = (point.Y - ((DeviceFrame.Bounds.Height - (size.Height * scale)) / halves)) / scale;
        return x < 0 || y < 0 || x >= size.Width || y >= size.Height ? null : new PixelPoint((int)x, (int)y);
    }

    /// <summary>Disposes the owned session when its workspace closes.</summary>
    /// <param name="sender">Event source.</param>
    /// <param name="args">Input or lifecycle event.</param>
    private async void OnClosed(object? sender, EventArgs args)
    {
        _start = null;
        await Model.DisposeAsync();
    }
}
