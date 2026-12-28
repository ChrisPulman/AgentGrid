// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Manages fixed tasks on one explicitly selected node at a time.</summary>
internal sealed partial class BotWindow : Window
{
    /// <summary>The connected Master.</summary>
    private readonly MainViewModel _main;

    /// <summary>Initializes a new instance of the <see cref="BotWindow"/> class.</summary>
    /// <param name="main">The Master.</param>
    internal BotWindow(MainViewModel main)
    {
        _main = main;
        InitializeComponent();
        Computer.ItemsSource = main.Hosts;
        Computer.SelectedIndex = 0;
    }

    /// <summary>Replaces the draft and grants when the user changes computer.</summary>
    /// <param name="sender">Node selector.</param>
    /// <param name="e">Selection details.</param>
    internal async void OnComputer(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: HostViewModel host })
        {
            return;
        }

        var model = new BotManager(_main, host);
        DataContext = model;
        await model.RefreshAsync();
    }

    /// <summary>Dispatches the selected operation through the node-bound editor.</summary>
    /// <param name="sender">Action button.</param>
    /// <param name="e">Click details.</param>
    internal async void OnAction(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not BotManager model || sender is not Button button)
        {
            return;
        }

        switch (button.Tag)
        {
            case "Refresh":
                {
                    await model.RefreshAsync();
                    break;
                }

            case "Preview":
                {
                    model.Preview();
                    break;
                }

            case "Review":
                {
                    model.Review();
                    break;
                }

            case "Open" when button.DataContext is BotRun run && model.Open(run):
                {
                    _main.Settings.Close();
                    Close();
                    break;
                }

            case string name when Enum.TryParse<BotAction>(name, out var action):
                {
                    model.Ask(action);
                    break;
                }
        }
    }
}
