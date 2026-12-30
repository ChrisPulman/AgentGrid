// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Owns a project-scoped terminal and its bounded output polling lifetime.</summary>
internal sealed partial class TerminalWindow : Window
{
    /// <summary>The read-only output timer.</summary>
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(750) };

    /// <summary>Whether session cleanup has completed.</summary>
    private int _cleaned;

    /// <summary>Whether closing cleanup is in progress.</summary>
    private int _closing;

    /// <summary>Initializes a new instance of the <see cref="TerminalWindow"/> class.</summary>
    /// <param name="model">The pinned terminal context.</param>
    internal TerminalWindow(TerminalViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        model.AddPane();
        _timer.Tick += OnRead;
        Opened += (_, _) => _timer.Start();
        Closing += OnClosing;
    }

    /// <summary>Creates another unstarted pane.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnSplit(object? sender, RoutedEventArgs args) => (DataContext as TerminalViewModel)?.AddPane();

    /// <summary>Fetches output while the window is open.</summary>
    /// <param name="sender">The timer.</param>
    /// <param name="args">The tick.</param>
    private async void OnRead(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref _closing) == 0 && DataContext is TerminalViewModel model)
        {
            await model.ReadAsync();
        }
    }

    /// <summary>Stops polling and closes the remote sessions before dismissing the window.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The closing event.</param>
    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (Volatile.Read(ref _cleaned) != 0)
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
        if (DataContext is TerminalViewModel model)
        {
            await model.CloseAsync();
        }

        _ = Interlocked.Exchange(ref _cleaned, 1);
        Close();
    }
}
