// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Shows cross-host task attention and inbox organization.</summary>
internal sealed partial class InboxView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="InboxView"/> class.</summary>
    public InboxView() => InitializeComponent();

    /// <summary>Handles the close action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CloseClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.Close();

    /// <summary>Handles the reset action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ResetClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.Reset();

    /// <summary>Handles the open action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    internal void OpenClick(object? sender, RoutedEventArgs e)
    {
        if (Row(sender) is not { } row)
        {
            return;
        }

        var window = this.FindAncestorOfType<MainWindow>();
        row.Open();
        window?.FindDescendantOfType<ThreadView>()?.FollowLatest();
    }

    /// <summary>Handles the pin action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void PinClick(object? sender, RoutedEventArgs e) => Row(sender)?.TogglePin();

    /// <summary>Handles the snooze action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SnoozeClick(object? sender, RoutedEventArgs e) => Row(sender)?.ToggleSnooze();

    /// <summary>Handles the settle action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SettleClick(object? sender, RoutedEventArgs e) => Row(sender)?.ToggleSettled();

    /// <summary>Handles the archive action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ArchiveClick(object? sender, RoutedEventArgs e) => Row(sender)?.ToggleArchive();

    /// <summary>Handles the read action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReadClick(object? sender, RoutedEventArgs e) => Row(sender)?.ToggleRead();

    /// <summary>Handles the mute action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void MuteClick(object? sender, RoutedEventArgs e) => Row(sender)?.ToggleMute();

    /// <summary>Handles the move action.</summary>
    /// <param name="sender">The action button.</param>
    /// <param name="e">The click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void MoveClick(object? sender, RoutedEventArgs e) => Row(sender)?.Move();

    /// <summary>Resolves a row from its command button.</summary>
    /// <param name="sender">The action button.</param>
    /// <returns>The bound row.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private InboxRow? Row(object? sender) => DataContext is InboxViewModel { IsOpen: true } ? (sender as Control)?.DataContext as InboxRow : null;
}
