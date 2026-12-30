// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Offers explicit actions for one independent terminal session.</summary>
internal sealed partial class TerminalPaneView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="TerminalPaneView"/> class.</summary>
    public TerminalPaneView() => InitializeComponent();

    /// <summary>Loads available agent CLIs for the initial selection.</summary>
    /// <param name="sender">The terminal selector.</param>
    /// <param name="args">The load event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnSelectorLoaded(object? sender, RoutedEventArgs args) => OnShowPrograms(sender, args);

    /// <summary>Refreshes available programs when the terminal selector is shown.</summary>
    /// <param name="sender">The selector for this pane.</param>
    /// <param name="args">The load or opening event.</param>
    internal async void OnShowPrograms(object? sender, EventArgs args)
    {
        if (sender is ComboBox { DataContext: TerminalPaneViewModel pane })
        {
            await pane.DiscoverAsync();
        }
    }

    /// <summary>Closes just this pane in a split window.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnRemovePane(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not TerminalPaneViewModel pane || TopLevel.GetTopLevel(this) is not TerminalWindow { DataContext: TerminalViewModel model } window)
        {
            return;
        }

        // Move focus before waiting for the host. A later click must win over a slow close.
        foreach (var child in window.GetVisualDescendants())
        {
            if (child is not TerminalSurface { IsEffectivelyVisible: true, DataContext: TerminalPaneViewModel { Live: true } other } surface || other == pane)
            {
                continue;
            }

            _ = surface.Focus();
            break;
        }

        await model.RemovePaneAsync(pane);
    }

    /// <summary>Starts the selected shell.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnStart(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.StartAsync();
        }
    }

    /// <summary>Reads output from the same session without resending commands.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnReconnect(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.ReadAsync();
        }
    }

    /// <summary>Sends the reviewed input.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnSend(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.SendAsync();
        }
    }

    /// <summary>Sends an explicit interrupt.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnInterrupt(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.InterruptAsync();
        }
    }

    /// <summary>Closes the selected shell.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnCloseSession(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.CloseAsync();
        }
    }

    /// <summary>Stages a quick command without executing it.</summary>
    /// <param name="sender">The quick command button.</param>
    /// <param name="args">The click.</param>
    internal void OnQuickCommand(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model && sender is Button { Tag: string command })
        {
            model.Input = command;
        }
    }

    /// <summary>Adds selected output to the task draft.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnUseOutput(object? sender, RoutedEventArgs args) => (DataContext as TerminalPaneViewModel)?.UseOutput(TerminalOutput.SelectedText);
}
