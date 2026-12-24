// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows the folders of a host. A click or Enter opens one, and the arrow keys only choose.</summary>
internal sealed partial class FolderBrowserView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="FolderBrowserView"/> class.</summary>
    public FolderBrowserView()
    {
        InitializeComponent();
        List.Tapped += OnTapped;

        // The list uses the same keys to select, and marks them as handled.
        List.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Moves the focus to the first item.</summary>
    /// <param name="list">The list.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void FocusFirst(ListBox list) => _ = (list.ContainerFromIndex(0) ?? list).Focus(NavigationMethod.Directional);

    /// <summary>Opens the folder that was clicked.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">The click.</param>
    private void OnTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is FolderBrowserViewModel model && args.Source is StyledElement { DataContext: FolderEntry entry })
        {
            _ = model.EnterAsync(entry);
        }
    }

    /// <summary>Opens the chosen folder.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">The key.</param>
    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key is not (Key.Enter or Key.Space) || DataContext is not FolderBrowserViewModel model || List.SelectedItem is not FolderEntry entry)
        {
            return;
        }

        args.Handled = true;
        _ = EnterAsync(model, entry);
    }

    /// <summary>Opens a folder and stays in the list, whose items are new then.</summary>
    /// <param name="model">The folders.</param>
    /// <param name="entry">The folder.</param>
    /// <returns>A task that ends when the folder is shown.</returns>
    private async Task EnterAsync(FolderBrowserViewModel model, FolderEntry entry)
    {
        var before = model.Entries;
        await model.EnterAsync(entry);
        if (model.Entries == before)
        {
            return;
        }

        Dispatcher.UIThread.Post(static list => FocusFirst((ListBox)list!), List, DispatcherPriority.Background);
    }
}
