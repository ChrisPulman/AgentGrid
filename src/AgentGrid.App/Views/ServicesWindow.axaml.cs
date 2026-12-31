// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews explicit loopback forwards for the selected project.</summary>
internal sealed partial class ServicesWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="ServicesWindow"/> class.</summary>
    /// <param name="model">Workspace service editor.</param>
    internal ServicesWindow(ServicesViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Activated += (_, _) => model.Refresh();
        Closed += (_, _) => model.Dispose();
        model.Refresh();
    }

    /// <summary>Gets the service editor.</summary>
    private ServicesViewModel Model => (ServicesViewModel)DataContext!;

    /// <summary>Approves the entered port for the local Master.</summary>
    /// <param name="sender">Approval control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnAllow(object? sender, RoutedEventArgs args) => await Model.SetApprovalAsync(true);

    /// <summary>Revokes the entered local approval.</summary>
    /// <param name="sender">Approval control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnRevoke(object? sender, RoutedEventArgs args) => await Model.SetApprovalAsync(false);

    /// <summary>Discovers approved listeners for the selected workspace.</summary>
    /// <param name="sender">Refresh action.</param>
    /// <param name="args">Click event.</param>
    internal async void OnList(object? sender, RoutedEventArgs args) => await Model.ListAsync();

    /// <summary>Creates the selected forward and shows its ready URL.</summary>
    /// <param name="sender">Forward action.</param>
    /// <param name="args">Click event.</param>
    internal async void OnOpen(object? sender, RoutedEventArgs args)
    {
        var mapping = await Model.OpenAsync();
        if (mapping is null || Model.Selected != mapping || !Model.CanPreview)
        {
            return;
        }

        ServicesTabs.SelectedIndex = 1;
        ServicesActive.ScrollIntoView(mapping);
    }

    /// <summary>Returns to discovery without opening a port.</summary>
    /// <param name="sender">Navigation control.</param>
    /// <param name="args">Click event.</param>
    internal void OnAvailable(object? sender, RoutedEventArgs args) => ServicesTabs.SelectedIndex = 0;

    /// <summary>Closes one selected forward.</summary>
    /// <param name="sender">Stop action.</param>
    /// <param name="args">Click event.</param>
    internal async void OnClose(object? sender, RoutedEventArgs args) => await Model.CloseAsync();

    /// <summary>Opens only the validated loopback address of an active mapping.</summary>
    /// <param name="sender">Preview action.</param>
    /// <param name="args">Click event.</param>
    internal async void OnPreview(object? sender, RoutedEventArgs args)
    {
        if (Model.CurrentPreview() is { } uri)
        {
            _ = await Launcher.LaunchUriAsync(uri);
        }
    }

    /// <summary>Copies the selected forward without launching the browser.</summary>
    /// <param name="sender">Copy action.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCopy(object? sender, RoutedEventArgs args)
    {
        if (Model.CurrentPreview() is not { } uri)
        {
            return;
        }

        try
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(uri.AbsoluteUri);
                Model.ReportCopy(uri, true);
                return;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException or NotSupportedException)
        {
            Model.ReportCopy(uri, false);
            return;
        }

        Model.ReportCopy(uri, false);
    }

    /// <summary>Refreshes active mappings without creating a new one.</summary>
    /// <param name="sender">Refresh action.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRefresh(object? sender, RoutedEventArgs args) => Model.Refresh();

    /// <summary>Cancels the pending operation.</summary>
    /// <param name="sender">Cancel action.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancel(object? sender, RoutedEventArgs args) => Model.Cancel();
}
