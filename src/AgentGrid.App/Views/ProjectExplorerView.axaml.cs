// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;

namespace AgentGrid.App.Views;

/// <summary>Shows the local tree and reviewed search results for the current workspace.</summary>
internal sealed partial class ProjectExplorerView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="ProjectExplorerView"/> class.</summary>
    public ProjectExplorerView() => InitializeComponent();

    /// <summary>Opens or expands the selected entry.</summary>
    /// <param name="sender">The tree.</param>
    /// <param name="args">The double click.</param>
    internal async void OnEntry(object? sender, TappedEventArgs args)
    {
        if (DataContext is WorkspaceBoard board)
        {
            await board.Explorer.OpenAsync();
        }
    }

    /// <summary>Activates the selected row with Enter.</summary>
    /// <param name="sender">The tree.</param>
    /// <param name="args">The key.</param>
    internal async void OnTreeKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || DataContext is not WorkspaceBoard board)
        {
            return;
        }

        args.Handled = true;
        await board.Explorer.OpenAsync();
    }

    /// <summary>Opens a file from its match preview.</summary>
    /// <param name="sender">The results.</param>
    /// <param name="args">The double click.</param>
    internal async void OnHit(object? sender, TappedEventArgs args)
    {
        if (DataContext is WorkspaceBoard board)
        {
            await board.Explorer.OpenHitAsync();
        }
    }
}
