// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Automation;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Creates automation rules and inspects durable deliveries.</summary>
internal sealed partial class AutomationWindow : Window
{
    /// <summary>Durable automation owner.</summary>
    private readonly AutomationCoordinator _coordinator;

    /// <summary>Whether queued refreshes must be discarded.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="AutomationWindow"/> class.</summary>
    /// <param name="coordinator">Durable automation owner.</param>
    internal AutomationWindow(AutomationCoordinator coordinator)
    {
        InitializeComponent();
        _coordinator = coordinator;
        DataContext = new AutomationViewModel(coordinator);
        Opened += (_, _) =>
        {
            _coordinator.Changed += OnChanged;
            Model.Refresh();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _coordinator.Changed -= OnChanged;
            Model.Secret = string.Empty;
        };
    }

    /// <summary>Gets the automation editor.</summary>
    private AutomationViewModel Model => (AutomationViewModel)DataContext!;

    /// <summary>Creates a durable route and shows its history.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    internal void OnCreate(object? sender, RoutedEventArgs args)
    {
        var count = Model.Routes.Length;
        Model.Create();
        if (Model.Routes.Length > count)
        {
            AutomationTabs.SelectedIndex = 0;
        }
    }

    /// <summary>Changes the selected route's enabled state.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnToggle(object? sender, RoutedEventArgs args) => Model.Toggle();

    /// <summary>Retries a failed or blocked delivery.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnRetry(object? sender, RoutedEventArgs args) => Model.Retry();

    /// <summary>Opens the selected delivery's child conversation.</summary>
    /// <param name="sender">Source control.</param>
    /// <param name="args">Event details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnOpen(object? sender, RoutedEventArgs args) => Model.Open();

    /// <summary>Marshals snapshots to the window's UI thread.</summary>
    /// <param name="sender">Automation owner.</param>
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
