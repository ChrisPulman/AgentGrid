// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens the device picker directly from the task prompt.</summary>
internal sealed partial class ComposerView
{
    /// <summary>The owned device viewer, preserving the lease while the task runs.</summary>
    private TestDevicesWindow? _devices;

    /// <summary>Shows the task-aware device workspace.</summary>
    /// <param name="sender">Device action.</param>
    /// <param name="args">Click.</param>
    internal void OnEmulator(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        if (_devices is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new TestDevicesWindow(main.CreateTestDevices());
        _devices = window;
        window.Closed += (_, _) => _devices = null;
        window.Show(owner);
        window.Activate();
    }

    /// <summary>Removes the preference without editing the prompt.</summary>
    /// <param name="sender">Clear button.</param>
    /// <param name="args">Click.</param>
    internal void OnRemoveDevice(object? sender, RoutedEventArgs args)
    {
        if (Composer is { } composer)
        {
            composer.Device = null;
        }
    }
}
