// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Reviews disposable machine costs and tracks release.</summary>
internal sealed partial class MachineWindow : Window
{
    /// <summary>Refreshes expiring quote controls while the window is visible.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Initializes a new instance of the <see cref="MachineWindow"/> class.</summary>
    /// <param name="model">Machine editor.</param>
    internal MachineWindow(MachineViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Activated += (_, _) => model.Refresh();
        _timer.Tick += (_, _) => model.CheckExpiration();
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            model.Dispose();
        };
        model.Refresh();
    }

    /// <summary>Gets the machine editor.</summary>
    private MachineViewModel Model => (MachineViewModel)DataContext!;

    /// <summary>Requests a quote for the reviewed draft.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnQuote(object? sender, RoutedEventArgs args)
    {
        await Model.QuoteAsync();
        if (Model.HasQuote)
        {
            MachineForm.ScrollToEnd();
        }
    }

    /// <summary>Schedules the approved quote.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnLaunch(object? sender, RoutedEventArgs args)
    {
        var reviewed = Model.Quote?.Id;
        await Model.LaunchAsync();
        if (!reviewed.HasValue || Model.Selected?.Id != reviewed)
        {
            return;
        }

        MachineTabs.SelectedIndex = 1;
        MachineLeases.ScrollIntoView(Model.Selected);
    }

    /// <summary>Requests cancellation and cleanup for one lease.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCancelLease(object? sender, RoutedEventArgs args) => await Model.CancelSelectedAsync();

    /// <summary>Retries pending resource cleanup.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnRetry(object? sender, RoutedEventArgs args) => await Model.RetrySelectedAsync();

    /// <summary>Refreshes durable lease state.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRefresh(object? sender, RoutedEventArgs args) => Model.Refresh();

    /// <summary>Cancels the current request.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancelRequest(object? sender, RoutedEventArgs args) => Model.CancelOperation();

    /// <summary>Chooses the owner-installed provider executable.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click event.</param>
    internal async void OnBrowse(object? sender, RoutedEventArgs args)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = "Choose a trusted machine provider program", AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            Model.Provider = path;
        }
    }
}
