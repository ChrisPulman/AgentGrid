// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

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
        AddHandler(ContextRequestedEvent, OnContext);
        AddHandler(LostFocusEvent, OnLostFocus);

        // The list handles these keys as well, but does nothing for a task that is selected already.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Lets the user write another name for a task.</summary>
    /// <param name="thread">The task.</param>
    internal void Rename(ThreadViewModel thread)
    {
        thread.BeginRename();

        // The box can take the focus only once it is shown.
        Dispatcher.UIThread.Post(FocusName, thread, DispatcherPriority.Loaded);
    }

    /// <summary>Moves to the box with the name of a task.</summary>
    /// <param name="thread">The task.</param>
    private void FocusName(object? thread)
    {
        foreach (var item in this.GetVisualDescendants())
        {
            if (item is not TextBox box || box.DataContext != thread)
            {
                continue;
            }

            _ = box.Focus();
            box.SelectAll();
            return;
        }
    }

    /// <summary>Shows what can be done with a task or a project.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="args">The click.</param>
    private void OnContext(object? sender, ContextRequestedEventArgs args)
    {
        if (args.Source is Control target and not TextBox && target.FindAncestorOfType<TextBox>() is null && DataContext is TaskListViewModel tasks)
        {
            args.Handled = TaskMenu.Show(target, tasks, Rename);
        }
    }

    /// <summary>Keeps the name when the user goes on somewhere else.</summary>
    /// <param name="sender">The view.</param>
    /// <param name="args">What has lost the focus.</param>
    private void OnLostFocus(object? sender, RoutedEventArgs args)
    {
        if (args.Source is TextBox { DataContext: ThreadViewModel thread })
        {
            (DataContext as TaskListViewModel)?.EndRename(thread, isKept: true);
        }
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
        if (args.Source is not Control { DataContext: ThreadViewModel thread } || DataContext is not TaskListViewModel tasks)
        {
            return;
        }

        if (thread.IsRenaming)
        {
            if (args.Key is Key.Enter or Key.Escape)
            {
                tasks.EndRename(thread, isKept: args.Key == Key.Enter);
                args.Handled = true;
            }

            return;
        }

        switch (args.Key)
        {
            case Key.Enter or Key.Space:
                {
                    Open(args.Source);
                    break;
                }

            case Key.F2 when args.KeyModifiers == KeyModifiers.None:
                {
                    Rename(thread);
                    break;
                }

            case Key.Delete:
                {
                    tasks.Owner.Delete(thread);
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Opens a task.</summary>
    /// <param name="source">What was used, which need not belong to a task.</param>
    private void Open(object? source)
    {
        if (source is Control { DataContext: ThreadViewModel { IsRenaming: false } thread } && DataContext is TaskListViewModel tasks)
        {
            tasks.Open(thread);
        }
    }
}
