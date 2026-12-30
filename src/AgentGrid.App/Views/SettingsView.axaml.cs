// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows all settings of the grid.</summary>
internal sealed partial class SettingsView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="SettingsView"/> class.</summary>
    public SettingsView()
    {
        InitializeComponent();
        UpdatesButton.Click += UpdateWindow.Open;
        NodeWorkspace.SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < NodeList.Width + NodeList.Margin.Left + NodeList.Margin.Right + NodeEditor.MaxWidth;
            NodeEditor.Width = Math.Min(NodeEditor.MaxWidth, args.NewSize.Width);
            NodePicker.Width = NodeEditor.Width;
            NodeList.IsVisible = !compact;
            NodePicker.IsVisible = compact;
        };
    }

    /// <summary>Reviews keyboard and accessibility settings without disturbing the active task.</summary>
    /// <param name="sender">Settings button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnPreferences(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window window || DataContext is not MainViewModel main)
        {
            return;
        }

        var dialog = new PreferencesWindow();
        dialog.Prepare(main);
        await dialog.ShowDialog(window);
        _ = EditPreferences.Focus();
    }

    /// <summary>Opens the local diagnostic center.</summary>
    /// <param name="sender">Diagnostics button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDiagnostics(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || DataContext is not MainViewModel main)
        {
            return;
        }

        var model = main.Diagnostics(PrepareIssueAsync);
        var dialog = new DiagnosticsWindow(model);
        await dialog.ShowDialog(owner);
        if (main.Settings.IsOpen)
        {
            _ = DiagnosticsButton.Focus();
        }
    }

    /// <summary>Opens Microsoft Teams setup.</summary>
    /// <param name="sender">The reporting button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnTeams(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is Window owner && DataContext is MainViewModel main)
        {
            await new TeamsWindow(main.Teams).ShowDialog(owner);
        }
    }

    /// <summary>Reviews historical token use and pooled capacity.</summary>
    /// <param name="sender">Reporting button.</param>
    /// <param name="args">Click details.</param>
    internal async void OnFleet(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || DataContext is not MainViewModel main)
        {
            return;
        }

        await new FleetWindow(main.OpenFleet()).ShowDialog(owner);
        _ = FleetReport.Focus();
    }

    /// <summary>Opens the application plugin manager.</summary>
    /// <param name="sender">The plugins button.</param>
    /// <param name="args">The click event.</param>
    internal async void OnPlugins(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            await new PluginsWindow().ShowDialog(window);
        }
    }

    /// <summary>Copies an approved local draft and opens a blank issue form with no evidence in the URL.</summary>
    /// <param name="text">The reviewed issue draft.</param>
    /// <returns>Whether the browser opened.</returns>
    private async Task<bool> PrepareIssueAsync(string text)
    {
        if (TopLevel.GetTopLevel(this) is not { Clipboard: { } clipboard } owner)
        {
            return false;
        }

        await clipboard.SetTextAsync(text);
        return await owner.Launcher.LaunchUriAsync(new("https://github.com/ChrisPulman/AgentGrid/issues/new"));
    }
}
