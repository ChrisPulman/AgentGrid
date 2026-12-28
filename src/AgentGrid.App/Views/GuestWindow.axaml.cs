// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Previews frozen history and moderates untrusted guest submissions.</summary>
internal sealed partial class GuestWindow : Window
{
    /// <summary>Refreshes guest expiry and queued submissions while the window is open.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Initializes a new instance of the <see cref="GuestWindow"/> class.</summary>
    /// <param name="model">The browser panel's persistent guest review state.</param>
    internal GuestWindow(GuestReviewViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        _timer.Tick += OnTick;
        Opened += (_, _) =>
        {
            Model.Refresh();
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
        };
    }

    /// <summary>Gets the shared review state.</summary>
    private GuestReviewViewModel Model => (GuestReviewViewModel)DataContext!;

    /// <summary>Captures an exact snapshot for explicit review.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCapture(object? sender, RoutedEventArgs args) => Model.Capture();

    /// <summary>Shares only the approved snapshot.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnShare(object? sender, RoutedEventArgs args) => Model.Share();

    /// <summary>Revokes all access for the current guest link.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    internal async void OnRevoke(object? sender, RoutedEventArgs args) => await Model.RevokeAsync();

    /// <summary>Rejects the selected submission without forwarding it.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnReject(object? sender, RoutedEventArgs args) => Model.Reject();

    /// <summary>Explicitly accepts and forwards the selected submission.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    internal async void OnAccept(object? sender, RoutedEventArgs args) => await Model.AcceptAsync();

    /// <summary>Copies a live link only after an explicit action.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="args">The click event.</param>
    internal async void OnCopy(object? sender, RoutedEventArgs args)
    {
        Model.Refresh();
        if (!Model.IsSharing)
        {
            GuestCopyStatus.Text = "This guest link is no longer active.";
            return;
        }

        if (Clipboard is not { } clipboard)
        {
            GuestCopyStatus.Text = "Clipboard unavailable. Select and copy the link above.";
            return;
        }

        try
        {
            await clipboard.SetTextAsync(Model.Link);
            GuestCopyStatus.Text = "Guest link copied. Transfer it privately.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            GuestCopyStatus.Text = "Could not copy the link. Select and copy the link above.";
        }
    }

    /// <summary>Updates expiration and pending replies.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">The tick event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnTick(object? sender, EventArgs args) => Model.Refresh();
}
