// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Wire;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows the pinned launch target and a direct terminal pane.</summary>
internal sealed partial class CliWindow : Window
{
    /// <summary>Refreshes live output.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(750) };

    /// <summary>Window lifetime state.</summary>
    private int _closing;

    /// <summary>Whether cleanup has completed.</summary>
    private int _clean;

    /// <summary>Initializes a new instance of the <see cref="CliWindow"/> class.</summary>
    /// <param name="model">Pinned target.</param>
    internal CliWindow(CliViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        _timer.Tick += async (_, _) => await model.PollAsync();
        Opened += async (_, _) =>
        {
            _timer.Start();
            await model.LoadAsync();
        };
        Closing += OnClosing;
    }

    /// <summary>Gets the launcher.</summary>
    private CliViewModel Model => (CliViewModel)DataContext!;

    /// <summary>Handles the select action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal void OnSelect(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not ComboBox { SelectedItem: CliProfile profile } choice)
        {
            return;
        }

        Model.Select(profile);
        choice.SelectedIndex = -1;
    }

    /// <summary>Handles the save action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void OnSave(object? sender, RoutedEventArgs args) => Model.Update(true);

    /// <summary>Handles the remove action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void OnRemove(object? sender, RoutedEventArgs args) => Model.Update(false);

    /// <summary>Handles the launch action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal async void OnLaunch(object? sender, RoutedEventArgs args) => await Model.LaunchAsync();

    /// <summary>Handles the stop action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal async void OnStop(object? sender, RoutedEventArgs args) => await Model.StopAsync();

    /// <summary>Handles the toggle action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void OnToggle(object? sender, RoutedEventArgs args) => Model.Toggle();

    /// <summary>Handles the return action.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void OnReturn(object? sender, RoutedEventArgs args) => Close();

    /// <summary>Releases the remote session before returning to chat.</summary>
    /// <param name="sender">Window.</param>
    /// <param name="args">Close request.</param>
    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (Volatile.Read(ref _clean) != 0)
        {
            return;
        }

        args.Cancel = true;
        if (Interlocked.Exchange(ref _closing, 1) != 0)
        {
            return;
        }

        IsEnabled = false;
        _timer.Stop();
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        await Model.StopAsync();
        _ = Interlocked.Exchange(ref _clean, 1);
        Close();
    }
}
