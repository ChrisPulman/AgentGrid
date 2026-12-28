// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Provides mobile device management from the sidebar.</summary>
internal sealed partial class SideView
{
    /// <summary>Opens explicit mobile listener and pairing controls.</summary>
    /// <param name="sender">Sidebar action.</param>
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
