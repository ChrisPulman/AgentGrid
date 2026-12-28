// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens effective configuration inspection for the selected project.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Opens the report on an explicitly chosen paired host.</summary>
    /// <param name="sender">The source button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnManaged(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is Window { DataContext: MainViewModel main } owner)
        {
            await new ManagedSettingsWindow(new(main)).ShowDialog(owner);
        }
    }
}
