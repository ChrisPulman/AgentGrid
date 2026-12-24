// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows how the grid uses a node.</summary>
internal sealed partial class NodeSettingsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="NodeSettingsView"/> class.</summary>
    public NodeSettingsView()
    {
        InitializeComponent();
        UseFolderButton.Click += (_, _) => UseFolder();
    }

    /// <summary>Uses the folder that is shown and closes the list. A command of the button would be gone with the list before it runs.</summary>
    private void UseFolder()
    {
        (DataContext as NodeViewModel)?.UseFolder();
        FolderButton.Flyout?.Hide();
    }
}
