// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Reviews shared project tools on an explicitly chosen host.</summary>
internal sealed partial class SharedToolsWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="SharedToolsWindow"/> class.</summary>
    /// <param name="model">The project-scoped management session.</param>
    internal SharedToolsWindow(SharedToolsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        RefreshButton.Click += async (_, _) => await model.SendAsync("list");
        NewButton.Click += (_, _) => model.New();
        TestButton.Click += async (_, _) => await model.SendAsync("test");
        InstallButton.Click += async (_, _) => await model.SendAsync("install");
        UpdateButton.Click += async (_, _) => await model.SendAsync("update");
        RemoveButton.Click += async (_, _) => await model.SendAsync("remove");
        RollbackButton.Click += async (_, _) => await model.SendAsync("rollback");
        CloseButton.Click += (_, _) => Close();
        Closed += (_, _) => model.Dispose();
    }
}
