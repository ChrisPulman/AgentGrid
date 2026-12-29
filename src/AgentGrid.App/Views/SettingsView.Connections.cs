// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Provides connection management in Settings.</summary>
internal sealed partial class SettingsView
{
    /// <summary>Shows WSL discovery and SSH profile connections.</summary>
    /// <param name="sender">Settings action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenRemotes(object? sender, RoutedEventArgs args)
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
    /// <param name="sender">Settings action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenMcpAccess(object? sender, RoutedEventArgs args)
    {
        if (DataContext is MainViewModel main && TopLevel.GetTopLevel(this) is Window owner)
        {
            new McpWindow(main.Access).Show(owner);
        }
    }

    /// <summary>Opens explicit mobile listener and pairing controls.</summary>
    /// <param name="sender">Settings action.</param>
    /// <param name="args">Click event.</param>
    internal void OpenMobile(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        foreach (var child in owner.OwnedWindows)
        {
            if (child is not MobileWindow mobile)
            {
                continue;
            }

            if (mobile.WindowState == WindowState.Minimized)
            {
                mobile.WindowState = WindowState.Normal;
            }

            mobile.Activate();
            return;
        }

        new MobileWindow(main.Mobile).Show(owner);
    }
}
