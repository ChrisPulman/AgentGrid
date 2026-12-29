// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens the Master-owned Teams setup session.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Reviews session relay settings and project grants.</summary>
    /// <param name="sender">Teams button.</param>
    /// <param name="args">Click details.</param>
    internal async void OnTeams(object? sender, RoutedEventArgs args)
    {
        if (DataContext is MainViewModel main)
        {
            await new TeamsWindow(main.Teams).ShowDialog(this);
        }
    }
}
