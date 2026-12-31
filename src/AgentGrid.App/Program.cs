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
    /// <summary>The preview arguments or temporary profile are invalid.</summary>
    private const int InvalidPreview = 2;

    /// <summary>The Linux desktop could not connect to an X display.</summary>
    private const int DisplayUnavailable = 3;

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

        if (Alternate(args) is { } operation)
        {
            return operation.GetAwaiter().GetResult();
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
        var builder = AppBuilder.Configure(() => app = new() { Folder = folder, Began = start, Instance = instance, EditorSettings = editorSettings });
        var code = StartDesktop(builder, args, Console.Error);

        if (app?.Next is { } next)
        {
            instance.Release();
            ProgramRestart.StartNext(next);
        }

        return code;
    }

    /// <summary>Selects a command that must bypass the installed instance and its update lifecycle.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The selected command or null for normal startup.</returns>
    private static Task<int>? Alternate(string[] args) => args switch
    {
        ["--usage-export", .. var export] => Task.FromResult(Services.Reporting.FleetHistory.Export(AgentGridPaths.Master, export)),
        ["--preview-frontend", var archive, var digest] => DevelopmentPreview.RunAsync(archive, digest),
        ["--preview-frontend", ..] => Task.FromResult(InvalidPreview),
        ["--isolated-frontend", ..] => Task.FromResult(RunPreview()),
        _ => null,
    };

    /// <summary>Runs only the desktop under a new profile, without opening a node or entering the update lifecycle.</summary>
    /// <returns>The desktop exit code.</returns>
    private static int RunPreview()
    {
        var home = Environment.GetEnvironmentVariable(AgentGridPaths.HomeVariable);
        return !string.IsNullOrWhiteSpace(home) && Path.IsPathFullyQualified(home) && Directory.Exists(home) && Directory.GetFileSystemEntries(home).Length == 0
            ? StartDesktop(AppBuilder.Configure(static () => new App { IsPreview = true }), [], Console.Error)
            : InvalidPreview;
    }

    /// <summary>Reports an unavailable Linux display without masking other startup failures.</summary>
    /// <param name="builder">The regular or isolated desktop.</param>
    /// <param name="args">Desktop arguments.</param>
    /// <param name="errors">Startup diagnostics before a window can open.</param>
    /// <returns>The desktop exit code.</returns>
    private static int StartDesktop(AppBuilder builder, string[] args, TextWriter errors)
    {
        try
        {
            return builder.UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception) when (OperatingSystem.IsLinux() && exception.Message == "XOpenDisplay failed")
        {
            errors.WriteLine("AgentGrid Master could not open the X display. Start it from a graphical session with X11 or XWayland and check DISPLAY. For a headless worker, run agentgrid-node.");
            return DisplayUnavailable;
        }
    }
}
