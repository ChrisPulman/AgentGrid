// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews notebook source and results around explicit execution consent.</summary>
internal sealed partial class NotebookView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="NotebookView"/> class.</summary>
    public NotebookView() => InitializeComponent();

    /// <summary>Requests consent to run the selected code cell.</summary>
    /// <param name="sender">The run button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRun(object? sender, RoutedEventArgs args) => (DataContext as NotebookPane)?.RequestRun();

    /// <summary>Stops the running cell and its kernel session.</summary>
    /// <param name="sender">The stop button.</param>
    /// <param name="args">The click.</param>
    internal async void OnStop(object? sender, RoutedEventArgs args)
    {
        if (DataContext is NotebookPane model)
        {
            await model.StopAsync();
        }
    }

    /// <summary>Applies the reviewed result to the notebook buffer without saving the file.</summary>
    /// <param name="sender">The apply button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnApply(object? sender, RoutedEventArgs args) => (DataContext as NotebookPane)?.Apply();
}
