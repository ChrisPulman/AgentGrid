// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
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
        if (args is [Rehearsal.Command])
        {
            // A node asks this before it installs the program. It shows that the program starts here, also on a computer without a screen.
            return 0;
        }

        // Whoever runs the node also looks after its programs. That is somebody else when the node is there already.
        // This comes before everything that needs a screen, so that a new version counts its starts even when it cannot show a window here.
        var folder = new ProgramFolder(ProgramRestart.Program, TimeProvider.System);
        var start = NodeHost.IsRunning(AgentGridPaths.Node) ? ProgramStart.Normal : folder.BeginAsync().GetAwaiter().GetResult();
        if (start == ProgramStart.Restart)
        {
            return RunNext(folder, args is [ProgramRestart.Minimized]);
        }

        App? app = null;
        var code = AppBuilder.Configure(() => app = new() { Folder = folder, Began = start })
            .UsePlatformDetect()
            .WithInterFont()
            .StartWithClassicDesktopLifetime(args);
        return app?.Next is { } isMinimized ? RunNext(folder, isMinimized) : code;
    }

    /// <summary>Starts the version that is in the place of this one now.</summary>
    /// <param name="folder">The program folder.</param>
    /// <param name="isMinimized">Whether its window stays out of the way.</param>
    /// <returns>Zero.</returns>
    private static int RunNext(ProgramFolder folder, bool isMinimized)
    {
        ProgramRestart.Run(() => folder.IsOnTrial, isMinimized);
        return 0;
    }
}
