// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows effective managed values, winning sources and locks.</summary>
internal sealed partial class ManagedSettingsWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="ManagedSettingsWindow"/> class.</summary>
    /// <param name="model">The captured settings inspection session.</param>
    internal ManagedSettingsWindow(ManagedSettingsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        RefreshButton.Click += async (_, _) => await model.RefreshAsync();
        CloseButton.Click += (_, _) => Close();
        Closed += (_, _) => model.Dispose();
    }
}
