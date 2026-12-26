// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace AgentGrid.App.Services;

/// <summary>Shows the program next to the clock, where the user finds it when its window is closed.</summary>
internal static class Tray
{
    /// <summary>Shows the icon.</summary>
    /// <param name="application">The program.</param>
    /// <param name="open">Shows the window.</param>
    /// <param name="quit">Closes the program.</param>
    internal static void Show(Application application, Action open, Action quit)
    {
        var openItem = new NativeMenuItem("Open AgentGrid");
        openItem.Click += (_, _) => open();
        var quitItem = new NativeMenuItem("Quit");
        quitItem.Click += (_, _) => quit();
        using var stream = AssetLoader.Open(new("avares://AgentGrid/Assets/AgentGrid.ico"));
        var icon = new TrayIcon { Icon = new(stream), ToolTipText = "AgentGrid", Menu = [openItem, new NativeMenuItemSeparator(), quitItem] };
        icon.Clicked += (_, _) => open();
        TrayIcon.SetIcons(application, [icon]);
    }

    /// <summary>Brings a window to the front, also one that is hidden or minimized.</summary>
    /// <param name="window">The window.</param>
    internal static void Reveal(Window window)
    {
        window.Show();
        window.WindowState = window.WindowState == WindowState.Minimized ? WindowState.Normal : window.WindowState;
        window.Activate();
    }
}
