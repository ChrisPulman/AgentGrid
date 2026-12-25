// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows the tasks under the names of their projects.</summary>
internal sealed partial class TaskListView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="TaskListView"/> class.</summary>
    public TaskListView()
    {
        InitializeComponent();
        AddHandler(TappedEvent, OnTapped);
        AddHandler(DoubleTappedEvent, OnTapped);

        // The list handles these keys as well, but does nothing for a task that is selected already.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Opens the task that was clicked. The one that is shown already gets its project back, because the user may have opened another one since.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnTapped(object? sender, TappedEventArgs args) => Open(args.Source);

    /// <summary>Opens the task that has the focus.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="args">The key.</param>
    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key is Key.Enter or Key.Space)
        {
            Open(args.Source);
        }
    }

    /// <summary>Opens a task.</summary>
    /// <param name="source">What was used, which need not belong to a task.</param>
    private void Open(object? source)
    {
        if (source is Control { DataContext: ThreadViewModel thread } && DataContext is TaskListViewModel tasks)
        {
            tasks.Open(thread);
        }
    }
}
