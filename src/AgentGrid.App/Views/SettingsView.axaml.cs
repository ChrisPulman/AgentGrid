// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows all settings of the grid.</summary>
internal sealed partial class SettingsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="SettingsView"/> class.</summary>
    public SettingsView() => InitializeComponent();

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
