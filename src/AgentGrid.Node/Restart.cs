// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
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

    /// <summary>Checks whether a new version has crashed. It is started again then until it gives up and brings the old one back.</summary>
    /// <param name="exitCode">Its exit code.</param>
    /// <returns>Whether it has.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasCrashedOnTrial(int exitCode) =>
        exitCode is not (0 or Program.Failure) && new ProgramFolder(_program, TimeProvider.System).IsOnTrial;

    /// <summary>Starts the program in the same terminal, and again for every other version, until it ends for good.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>Its exit code.</returns>
    [SupportedOSPlatform("windows")]
    private static async Task<int> WatchAsync(string[] args)
    {
        // The program gets Ctrl+C from the terminal as well and stops by itself. It must not start again after that.
        using var stop = new CancellationTokenSource();
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        while (true)
        {
            var start = new ProcessStartInfo(_program, args) { KillOnParentExit = true };
            start.Environment[WatchedVariable] = "1";
            using var process = await Persistence.RunAsync(() => Task.FromResult(Process.Start(start)!), CancellationToken.None).ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
            var isReplaced = status.ExitCode == ExitCode;
            if (!isReplaced && !HasCrashedOnTrial(status.ExitCode))
            {
                return status.ExitCode;
            }

            await Task.Delay(isReplaced ? TimeSpan.Zero : _pause, stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (stop.IsCancellationRequested)
            {
                return isReplaced ? 0 : status.ExitCode;
            }
        }
    }
}
