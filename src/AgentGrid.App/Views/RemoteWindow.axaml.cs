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
    /// <summary>Opens the Master machine lifecycle service on demand.</summary>
    private readonly Func<MachineViewModel>? _machines;

    /// <summary>Initializes a new instance of the <see cref="RemoteWindow"/> class.</summary>
    /// <param name="model">The remote connection editor.</param>
    /// <param name="machines">Creates the optional disposable machine editor.</param>
    internal RemoteWindow(RemoteViewModel model, Func<MachineViewModel>? machines = null)
    {
        InitializeComponent();
        _machines = machines;
        ShowMachines.IsVisible = machines is not null;
        DataContext = model;
        Activated += (_, _) => model.Refresh();
        Closed += (_, _) => model.Dispose();
        model.Refresh();
    }

    /// <summary>Gets the remote editor.</summary>
    private RemoteViewModel Model => (RemoteViewModel)DataContext!;

    /// <summary>Opens disposable cloud task provisioning.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal void OnMachines(object? sender, RoutedEventArgs args)
    {
        MachineViewModel? model = null;
        try
        {
            if (_machines is null)
            {
                return;
            }

            model = _machines();
            new MachineWindow(model).Show(this);
            MachineOpenError.IsVisible = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            model?.Dispose();
            MachineOpenError.Text = $"Cannot open task machines. {error.Message}";
            MachineOpenError.IsVisible = true;
        }
    }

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
