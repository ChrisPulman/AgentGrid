// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Remote;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Updates;
using Avalonia;

[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]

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
        AgentGrid.Engine.Projects.GitInteraction.Initialize();
        if (RemoteAskPass.TryRun(args, out var authenticationCode))
        {
            return authenticationCode;
        }

        if (args is ["--usage-export", .. var export])
        {
            return Services.Reporting.FleetHistory.Export(AgentGridPaths.Master, export);
        }

        var editorSettings = EditorBridgeSettings.TakeEnvironment();
        if (args is [Rehearsal.Command])
        {
            // A node asks this before it installs the program. It shows that the program starts here, also on a computer without a screen.
            return 0;
        }

        var folder = new ProgramFolder(ProgramRestart.Program, TimeProvider.System);
        if (args is [ProgramRestart.Watch, .. var rest])
        {
            // This process has no window, so nothing in the system waits for it.
            ProgramRestart.Run(folder, ProgramRestart.ReadMode(rest));
            return 0;
        }

        var mode = ProgramRestart.ReadMode(args);
        using var instance = SingleInstance.TryOpen(AgentGridPaths.Master, shows: mode.Length == 0);
        if (instance is null)
        {
            return 0;
        }

        // Whoever runs the node also looks after its programs. That is somebody else when the node is there already.
        // This comes before everything that needs a screen, so that a new version counts its starts even when it cannot show a window here.
        ProgramRestart.WaitForService(folder);
        var start = NodeHost.IsRunning(AgentGridPaths.Node) ? ProgramStart.Normal : folder.BeginAsync().GetAwaiter().GetResult();
        if (start == ProgramStart.Restart)
        {
            instance.Release();
            ProgramRestart.Run(folder, mode);
            return 0;
        }

        App? app = null;
        var code = AppBuilder.Configure(() => app = new() { Folder = folder, Began = start, Instance = instance, EditorSettings = editorSettings })
            .UsePlatformDetect()
            .WithInterFont()
            .StartWithClassicDesktopLifetime(args);

        if (app?.Next is { } next)
        {
            instance.Release();
            ProgramRestart.StartNext(next);
        }

        return code;
    }
}
