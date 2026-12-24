// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Engine.Updates;

namespace AgentGrid.Node;

/// <summary>Goes on as the version that has just taken the place of this program.</summary>
internal static partial class Restart
{
    /// <summary>The exit code that asks whoever started this program to start it again. The new version is in its place then.</summary>
    internal const int ExitCode = 75;

    /// <summary>Tells a program in a terminal that the one before it is still there and starts the next one.</summary>
    private const string WatchedVariable = "AGENTGRID_WATCHED";

    /// <summary>How long to wait before a new version that has crashed is started again.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromSeconds(1);

    /// <summary>The program. Linux forgets the path of a program once another file has its place, so it is read at the start.</summary>
    private static readonly string _program = Environment.ProcessPath!;

    /// <summary>Gets the path of this program.</summary>
    public static string Location => _program;

    /// <summary>Starts the program again with the same arguments.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="isWatched">Whether a service starts it again.</param>
    /// <returns>The exit code for the one who waits for this program.</returns>
    internal static async Task<int> RunAsync(string[] args, bool isWatched)
    {
        if (!OperatingSystem.IsWindows())
        {
            // The new program takes over the process, so a service manager, a container or a terminal does not notice a change.
            _ = Replace(_program, [_program, .. args, null]);
            return ExitCode;
        }

        return isWatched || Environment.GetEnvironmentVariable(WatchedVariable) is not null ? ExitCode : await WatchAsync(args).ConfigureAwait(false);
    }

    /// <summary>Replaces the running program. It returns only when that does not work.</summary>
    /// <param name="path">The program.</param>
    /// <param name="arguments">Its name and arguments, and an empty entry at the end.</param>
    /// <returns>Less than zero.</returns>
    [LibraryImport("libc", EntryPoint = "execv", StringMarshalling = StringMarshalling.Utf8)]
    [UnsupportedOSPlatform("windows")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Replace(string path, [In] string?[] arguments);

    /// <summary>Starts the program in the same terminal, and again for every other version, until it ends for good.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>Its exit code.</returns>
    [SupportedOSPlatform("windows")]
    private static async Task<int> WatchAsync(string[] args)
    {
        // The program gets Ctrl+C from the terminal as well and stops by itself.
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, static context => context.Cancel = true);
        while (true)
        {
            var start = new ProcessStartInfo(_program, args) { KillOnParentExit = true };
            start.Environment[WatchedVariable] = "1";
            using var process = Process.Start(start)!;
            var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
            if (status.ExitCode == ExitCode)
            {
                continue;
            }

            // A new version that crashes is started again until it gives up and brings the old one back.
            if (status.ExitCode is 0 or Program.Failure || !new ProgramFolder(_program, TimeProvider.System).IsOnTrial)
            {
                return status.ExitCode;
            }

            await Task.Delay(_pause).ConfigureAwait(false);
        }
    }
}
