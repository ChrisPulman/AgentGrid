// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Shows the folded panel: a narrow bar with a symbol for each task and each way to go.</summary>
internal sealed partial class RailView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="RailView"/> class.</summary>
    public RailView()
    {
        InitializeComponent();
        UpdatesButton.Click += UpdateWindow.Open;
        ProjectList.AddHandler(TappedEvent, (_, _) => ProjectButton.Flyout?.Hide());
        TaskIcons.AddHandler(TappedEvent, OnTapped);
        TaskIcons.AddHandler(ContextRequestedEvent, OnContext);
    }

    /// <summary>Opens the task that was clicked, also when it is shown already and the user has opened another project since.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">The click.</param>
    private void OnTapped(object? sender, TappedEventArgs args)
    {
        if (args.Source is Control { DataContext: ThreadViewModel thread })
        {
            (DataContext as MainViewModel)?.Open(thread);
        }
    }

    /// <summary>Shows what can be done with a task. A name is written in the open panel.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="args">The click.</param>
    private void OnContext(object? sender, ContextRequestedEventArgs args)
    {
        if (args.Source is Control target && DataContext is MainViewModel main)
        {
            args.Handled = TaskMenu.Show(target, main.Tasks, thread =>
            {
                main.Panel.Open();
                this.FindAncestorOfType<MainWindow>()?.Rename(thread);
            });
        }
    }
}
