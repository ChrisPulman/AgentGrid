// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Is the main window.</summary>
internal sealed partial class MainWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
    {
        InitializeComponent();
        PromptBox.AddHandler(KeyDownEvent, OnPromptKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Sends the task with Ctrl+Enter, or Cmd+Enter on macOS.</summary>
    /// <param name="sender">The text box.</param>
    /// <param name="args">The key.</param>
    private void OnPromptKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0)
        {
            return;
        }

        args.Handled = true;
        (DataContext as MainViewModel)?.Send();
    }
}
