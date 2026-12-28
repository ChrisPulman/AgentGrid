// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens project groups from the project tools.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Shows a reviewable collection of local project roots.</summary>
    /// <param name="sender">The project groups button.</param>
    /// <param name="args">The click.</param>
    internal async void OnGroups(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        try
        {
            await new ProjectGroupWindow(main.ManageGroups()).ShowDialog(owner);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            main.Confirm.Tell("Cannot open project groups", error.Message);
        }
    }
}
