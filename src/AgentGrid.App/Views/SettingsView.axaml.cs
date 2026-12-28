// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows all settings of the grid.</summary>
internal sealed partial class SettingsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="SettingsView"/> class.</summary>
    public SettingsView() => InitializeComponent();

    /// <summary>Reviews keyboard and accessibility settings without disturbing the active task.</summary>
    /// <param name="sender">Settings button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnPreferences(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window window || DataContext is not MainViewModel main)
        {
            return;
        }

        var dialog = new PreferencesWindow();
        dialog.Prepare(main);
        await dialog.ShowDialog(window);
        _ = EditPreferences.Focus();
    }

    /// <summary>Reviews historical token use and pooled capacity.</summary>
    /// <param name="sender">The reporting button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnFleet(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || DataContext is not MainViewModel main)
        {
            return;
        }

        await new FleetWindow(main.OpenFleet()).ShowDialog(owner);
        _ = FleetReport.Focus();
    }

    /// <summary>Opens the application plugin manager.</summary>
    /// <param name="sender">The plugins button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnPlugins(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            await new PluginsWindow().ShowDialog(window);
        }
    }
}
