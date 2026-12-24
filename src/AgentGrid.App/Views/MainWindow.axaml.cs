// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows projects and tasks on the left, the selected task in the middle, and the grid or the project on the right.</summary>
internal sealed partial class MainWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
    {
        InitializeComponent();

        // The user may have changed files in another program.
        Activated += OnActivated;
    }

    /// <summary>Reads the project again.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The event.</param>
    private void OnActivated(object? sender, EventArgs args) => _ = (DataContext as MainViewModel)?.Projects.Selected.RefreshAsync();
}
