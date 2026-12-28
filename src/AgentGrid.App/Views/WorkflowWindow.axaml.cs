// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Workflows;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Edits definitions and inspects durable execution timelines.</summary>
internal sealed partial class WorkflowWindow : Window
{
    /// <summary>Execution owner.</summary>
    private readonly WorkflowCoordinator _coordinator;

    /// <summary>Whether the window is closed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="WorkflowWindow"/> class.</summary>
    /// <param name="coordinator">Execution owner.</param>
    /// <param name="host">Child task navigator.</param>
    internal WorkflowWindow(WorkflowCoordinator coordinator, IWorkflowHost host)
    {
        InitializeComponent();
        _coordinator = coordinator;
        DataContext = new WorkflowViewModel(coordinator, host);
        Opened += (_, _) =>
        {
            _coordinator.Changed += OnChanged;
            Model.Refresh();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _coordinator.Changed -= OnChanged;
        };
    }

    /// <summary>Gets the editor.</summary>
    private WorkflowViewModel Model => (WorkflowViewModel)DataContext!;

    /// <summary>Adds a step.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAdd(object? sender, RoutedEventArgs args) => Model.AddStep();

    /// <summary>Removes a step.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRemove(object? sender, RoutedEventArgs args) => Model.RemoveStep();

    /// <summary>Moves a step up.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnUp(object? sender, RoutedEventArgs args) => Model.MoveStep(-1);

    /// <summary>Moves a step down.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnDown(object? sender, RoutedEventArgs args) => Model.MoveStep(1);

    /// <summary>Starts a durable workflow.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal void OnCreate(object? sender, RoutedEventArgs args)
    {
        var count = Model.Runs.Length;
        Model.Create();
        if (Model.Runs.Length > count)
        {
            WorkflowTabs.SelectedIndex = 0;
        }
    }

    /// <summary>Approves the current step.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnApprove(object? sender, RoutedEventArgs args) => Model.Act("approve");

    /// <summary>Declines the current step.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnDecline(object? sender, RoutedEventArgs args) => Model.Act("decline");

    /// <summary>Delivers the exact entered signal.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnSignal(object? sender, RoutedEventArgs args) => Model.Act("signal");

    /// <summary>Retries a failed step.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRetry(object? sender, RoutedEventArgs args) => Model.Act("retry");

    /// <summary>Resumes a blocked run after review.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnResume(object? sender, RoutedEventArgs args) => Model.Act("resume");

    /// <summary>Cancels a workflow and requests cleanup.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancel(object? sender, RoutedEventArgs args) => Model.Act("cancel");

    /// <summary>Confirms an absent child only after explicit verification.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal void OnAbsent(object? sender, RoutedEventArgs args)
    {
        if (!Model.ConfirmAbsent)
        {
            return;
        }

        Model.Act("absent");
    }

    /// <summary>Opens a timeline child's conversation.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnOpenChild(object? sender, RoutedEventArgs args) => Model.OpenChild();

    /// <summary>Refreshes committed snapshots on the Master dispatcher.</summary>
    /// <param name="sender">Execution owner.</param>
    /// <param name="args">Event details.</param>
    private void OnChanged(object? sender, EventArgs args)
    {
        if (_closed)
        {
            return;
        }

        Model.Refresh();
    }
}
