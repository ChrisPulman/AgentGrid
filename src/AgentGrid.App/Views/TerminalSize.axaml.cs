// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Changes the dimensions of a running terminal.</summary>
internal sealed partial class TerminalSize : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="TerminalSize"/> class.</summary>
    public TerminalSize() => InitializeComponent();

    /// <summary>Applies requested terminal dimensions.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnResize(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TerminalPaneViewModel model)
        {
            await model.ResizeAsync();
        }
    }
}
