// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews remote setup and shows paired WSL and SSH nodes.</summary>
internal sealed partial class RemoteWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="RemoteWindow"/> class.</summary>
    /// <param name="model">The remote connection editor.</param>
    internal RemoteWindow(RemoteViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Activated += (_, _) => model.Refresh();
        Closed += (_, _) => model.Dispose();
        model.Refresh();
    }

    /// <summary>Gets the remote editor.</summary>
    private RemoteViewModel Model => (RemoteViewModel)DataContext!;

    /// <summary>Refreshes distributions and configured SSH profile names.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnDiscover(object? sender, RoutedEventArgs args) => await Model.DiscoverAsync();

    /// <summary>Creates and connects the explicitly approved target.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnConnect(object? sender, RoutedEventArgs args) => await Model.ConnectAsync();

    /// <summary>Reconnects the selected existing profile.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnReconnect(object? sender, RoutedEventArgs args) => await Model.ReconnectAsync();

    /// <summary>Cancels the active attempt without removing remote files.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancel(object? sender, RoutedEventArgs args) => Model.Cancel();

    /// <summary>Chooses the executable that may be copied after consent.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnBrowse(object? sender, RoutedEventArgs args)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose a trusted executable for the remote system", AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            Model.Binary = path;
        }
    }
}
