// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows explicitly loaded file, terminal, diff or URL workspace content.</summary>
internal sealed partial class WorkspaceContent : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="WorkspaceContent"/> class.</summary>
    public WorkspaceContent() => InitializeComponent();

    /// <summary>Loads available agent CLIs for the initial selection.</summary>
    /// <param name="sender">The terminal selector.</param>
    /// <param name="args">The load event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnSelectorLoaded(object? sender, RoutedEventArgs args) => OnShowPrograms(sender, args);

    /// <summary>Refreshes available programs when the terminal selector is shown.</summary>
    /// <param name="sender">The selector for this pane.</param>
    /// <param name="args">The load or opening event.</param>
    internal async void OnShowPrograms(object? sender, EventArgs args)
    {
        if (sender is ComboBox { DataContext: TerminalPaneViewModel pane })
        {
            await pane.DiscoverAsync();
        }
    }

    /// <summary>Saves only the file with keyboard focus.</summary>
    /// <param name="sender">The source editor.</param>
    /// <param name="args">The editor key gesture.</param>
    internal async void OnEditorKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.S || args.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta) || DataContext is not WorkspaceResource resource)
        {
            return;
        }

        args.Handled = true;
        await resource.SaveAsync();
    }

    /// <summary>Opens a temporary read-only PDF or media preview in the system browser.</summary>
    /// <param name="sender">The preview action.</param>
    /// <param name="args">The click.</param>
    internal async void OnPlay(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource resource && TopLevel.GetTopLevel(this) is { } top)
        {
            await resource.PlayAsync(top.Launcher.LaunchUriAsync);
        }
    }

    /// <summary>Toggles save-time conversions.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal void OnOptions(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource resource)
        {
            resource.OptionsVisible = !resource.OptionsVisible;
        }
    }

    /// <summary>Saves the reviewed file edit.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnSave(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource resource)
        {
            await resource.SaveAsync();
        }
    }

    /// <summary>Restores the original loaded file snapshot.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRevert(object? sender, RoutedEventArgs args) => (DataContext as WorkspaceResource)?.Revert();

    /// <summary>Retries loading missing content without launching it.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnReload(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource { IsTerminal: true, Project.IsNone: true } && TopLevel.GetTopLevel(this) is MainWindow owner)
        {
            owner.ChooseWorkspaceProject();
            return;
        }

        if (DataContext is WorkspaceResource resource)
        {
            await resource.LoadAsync();
        }
    }

    /// <summary>Reads the selected diff without affecting the conversation comparison.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnReadDiff(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource resource)
        {
            await resource.ReadDiffAsync();
        }
    }

    /// <summary>Opens only the explicitly reviewed and validated HTTP or HTTPS URL.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnOpenBrowser(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceResource { Address: { } address } && TopLevel.GetTopLevel(this) is { } top)
        {
            _ = await top.Launcher.LaunchUriAsync(address);
        }
    }
}
