// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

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
        if (DataContext is TerminalPaneViewModel pane && TopLevel.GetTopLevel(this) is TerminalWindow { DataContext: TerminalViewModel model })
        {
            await model.RemovePaneAsync(pane);
        }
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

    /// <summary>Applies requested terminal dimensions.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnResize(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.ResizeAsync();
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

    /// <summary>Forwards terminal navigation without executing the input draft.</summary>
    /// <param name="sender">Key button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnKey(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not TerminalPaneViewModel model || sender is not Button { Content: string key })
        {
            return;
        }

        var sequence = key switch
        {
            "↑" => "\u001b[A",
            "↓" => "\u001b[B",
            "←" => "\u001b[D",
            "→" => "\u001b[C",
            "Tab" => "\t",
            "Esc" => "\u001b",
            "Enter" => "\r",
            _ => string.Empty,
        };
        await model.KeyAsync(sequence);
    }
}
