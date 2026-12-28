// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens user-managed Git checkouts for the local project.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Shows the local registry without starting Git or running commands.</summary>
    /// <param name="sender">The toolbar action.</param>
    /// <param name="args">The click.</param>
    internal async void OnWorktrees(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProjectViewModel project || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        try
        {
            await new WorktreeWindow(main.ManageWorktrees(project)).ShowDialog(owner);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            main.Confirm.Tell("Cannot open task worktrees", error.Message);
        }
    }

    /// <summary>Opens project planning without connecting to any tracker automatically.</summary>
    /// <param name="sender">Toolbar action.</param>
    /// <param name="args">Click.</param>
    internal async void OnPlanning(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProjectViewModel project || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        try
        {
            await new TrackerWindow(main, project.Info).ShowDialog(owner);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            main.Confirm.Tell("Cannot open planning", error.Message);
        }
    }
}
