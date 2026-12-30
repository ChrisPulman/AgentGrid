// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Sends navigation keys to the active terminal.</summary>
internal sealed partial class TerminalKeys : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="TerminalKeys"/> class.</summary>
    public TerminalKeys() => InitializeComponent();

    /// <summary>Forwards terminal navigation without executing the input draft.</summary>
    /// <param name="sender">Key button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnKey(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not TerminalPaneViewModel model || sender is not Button { Content: string key })
        {
            return;
        }

        var sequence = key switch
        {
            "↑" => "\u001b[A",
            "↓" => "\u001b[B",
            "←" => "\u001b[D",
            "→" => "\u001b[C",
            "Tab" => "\t",
            "Esc" => "\u001b",
            "Enter" => "\r",
            _ => string.Empty,
        };
        await model.KeyAsync(sequence);
    }
}
