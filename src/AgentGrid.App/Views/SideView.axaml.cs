// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Shows the projects and tasks, and the way to the settings.</summary>
internal sealed partial class SideView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="SideView"/> class.</summary>
    public SideView()
    {
        InitializeComponent();
        UpdatesButton.Click += UpdateWindow.Open;
        DataContextChanged += (_, _) => FollowFinder();
    }

    /// <summary>Lets the user write another name for a task.</summary>
    /// <param name="thread">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Rename(ThreadViewModel thread) => TaskList.Rename(thread);

    /// <summary>Shows workflow planning and the saved timeline.</summary>
    /// <param name="sender">Sidebar action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenWorkflows(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        main.StartWorkflows();
        if (main.Workflows is { } coordinator)
        {
            new WorkflowWindow(coordinator, main).Show(owner);
        }
    }

    /// <summary>Shows recurring schedules and signed event routes.</summary>
    /// <param name="sender">Sidebar action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenAutomation(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        main.StartAutomation();
        if (main.Automation is { } coordinator)
        {
            new AutomationWindow(coordinator).Show(owner);
        }
    }

    /// <summary>Shows WSL discovery and SSH profile connections.</summary>
    /// <param name="sender">Sidebar action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenRemotes(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var model = new RemoteViewModel(main);
        new RemoteWindow(model, () => new MachineViewModel(main.Machines)).Show(owner);
        _ = model.DiscoverAsync();
    }

    /// <summary>Shows explicit assistant permissions and active client access.</summary>
    /// <param name="sender">Sidebar action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenMcpAccess(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (DataContext is MainViewModel main && TopLevel.GetTopLevel(this) is Window owner)
        {
            new McpWindow(main.Access).Show(owner);
        }
    }

    /// <summary>Closes the list of folders when the user has opened a project, so that the project is in view.</summary>
    private void FollowFinder()
    {
        if (DataContext is MainViewModel main)
        {
            main.Projects.Finder.OnAdded = () => OpenProject.Flyout?.Hide();
        }
    }
}
