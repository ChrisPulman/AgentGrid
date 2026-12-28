// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Keeps the release offer, installation and restart in a single dialog.</summary>
internal sealed partial class UpdateWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="UpdateWindow"/> class.</summary>
    /// <param name="main">The running desktop.</param>
    internal UpdateWindow(MainViewModel main)
    {
        InitializeComponent();
        DataContext = main;
        CloseButton.Click += (_, _) => Close();
        LaterButton.Click += (_, _) =>
        {
            main.Release.Postpone();
            Close();
        };
    }

    /// <summary>Opens the same update center from the sidebar, rail and settings.</summary>
    /// <param name="sender">The invoking control.</param>
    /// <param name="args">The click.</param>
    internal static async void Open(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: MainViewModel main } button || TopLevel.GetTopLevel(button) is not Window owner)
        {
            return;
        }

        await new UpdateWindow(main).ShowDialog(owner);
        _ = button.Focus();
    }
}
