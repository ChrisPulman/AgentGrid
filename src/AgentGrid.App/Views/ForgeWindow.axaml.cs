// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews changes on the forge authenticated by the selected node.</summary>
internal sealed partial class ForgeWindow : Window
{
    /// <summary>The current review.</summary>
    private readonly ForgeManager _model;

    /// <summary>Explicit commands.</summary>
    private readonly Dictionary<string, Action> _commands;

    /// <summary>Initializes a new instance of the <see cref="ForgeWindow"/> class.</summary>
    /// <param name="model">Review actions.</param>
    /// <param name="place">Pinned location.</param>
    internal ForgeWindow(ForgeManager model, string place)
    {
        InitializeComponent();
        KeyDown += DialogKeys.Dismiss;
        _model = model;
        DataContext = model;
        Title = $"Change requests · {place}";
        _commands = new()
        {
            ["refresh"] = () => _ = model.RefreshAsync(),
            ["generate"] = () => _ = model.GenerateAsync(),
            ["publish"] = model.Publish,
            ["checkout"] = () => model.Apply(false),
            ["merge"] = () => model.Apply(true),
            ["fix"] = () => _ = PrepareAsync(),
        };
        Opened += (_, _) => _ = model.RefreshAsync();
        Closing += (_, args) => args.Cancel = model.Busy;
    }

    /// <summary>Routes commands and stack navigation.</summary>
    /// <param name="sender">Button.</param>
    /// <param name="args">Click.</param>
    internal void OnAction(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button button || _model.Busy || _model.Confirm.IsOpen)
        {
            return;
        }

        if (button.DataContext is ForgeChange change)
        {
            _ = _model.InspectAsync(change);
        }
        else if (button.Tag is string key && _commands.TryGetValue(key, out var run))
        {
            run();
        }
    }

    /// <summary>Returns to the composer only when the task is ready.</summary>
    /// <returns>The validation operation.</returns>
    private async Task PrepareAsync()
    {
        await _model.FixAsync();
        if (_model.Prepared)
        {
            Close();
        }
    }
}
