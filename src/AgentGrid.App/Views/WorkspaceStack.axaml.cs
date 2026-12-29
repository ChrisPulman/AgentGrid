// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Provides the controls for one live group.</summary>
internal sealed partial class WorkspaceStack : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="WorkspaceStack"/> class.</summary>
    public WorkspaceStack()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnActive, RoutingStrategies.Tunnel, handledEventsToo: true);
        GotFocus += OnActive;
    }

    /// <summary>Gets the workspace that owns this group.</summary>
    private WorkspaceBoard? Board => this.FindAncestorOfType<WorkspaceDock>()?.DataContext as WorkspaceBoard;

    /// <summary>Marks the keyboard destination.</summary>
    /// <param name="active">Whether this group receives commands.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Highlight(bool active) => Frame.Classes.Set("activeGroup", active);

    /// <summary>Restores keyboard focus to the tab selector.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void FocusTabs() => _ = Selector.Focus();

    /// <summary>Offers access to the hidden empty group.</summary>
    /// <param name="visible">Whether the other group is hidden.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowOther(bool visible) => OtherGroup.IsVisible = visible;

    /// <summary>Reveals and selects the other workspace group.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal void OnOtherGroup(object? sender, RoutedEventArgs args)
    {
        if (Board is not { } board)
        {
            return;
        }

        board.Activate(board.Active == board.Left ? board.Right : board.Left);
        this.FindAncestorOfType<WorkspaceDock>()?.FocusActive();
    }

    /// <summary>Activates the group before a control is used.</summary>
    /// <param name="sender">The control.</param>
    /// <param name="args">The routed event.</param>
    internal void OnActive(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceGroup group)
        {
            Board?.Activate(group);
        }
    }

    /// <summary>Changes pin state.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnPin(object? sender, RoutedEventArgs args) => Board?.Pin();

    /// <summary>Transfers a page.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal void OnMove(object? sender, RoutedEventArgs args)
    {
        Board?.Move();
        this.FindAncestorOfType<WorkspaceDock>()?.FocusActive();
    }

    /// <summary>Releases the selected page.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnClosePage(object? sender, RoutedEventArgs args)
    {
        if (Board is { } board)
        {
            await board.ClosePageAsync();
        }
    }
}
