// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Routes the selected checkout into the Git review window.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Shows branch history, comparisons and staging controls.</summary>
    /// <param name="sender">The review button.</param>
    /// <param name="args">The click.</param>
    internal async void OnGitReview(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProjectViewModel project || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        try
        {
            await new GitReviewWindow(main.ReviewGit(project)).ShowDialog(owner);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            main.Confirm.Tell("Cannot open Git review", error.Message);
        }
    }
}
