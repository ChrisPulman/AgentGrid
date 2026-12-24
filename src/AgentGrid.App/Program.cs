// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Updates;
using Avalonia;

namespace AgentGrid.App;

/// <summary>Starts the desktop application.</summary>
internal static class Program
{
    /// <summary>Starts the application.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>Zero on success.</returns>
    [STAThread]
    internal static int Main(string[] args)
    {
        // A node asks this before it installs the program. It shows that the program starts here, also on a computer without a screen.
        return args is [Rehearsal.Command] ? 0 : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Configures the application.</summary>
    /// <returns>The configuration.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
