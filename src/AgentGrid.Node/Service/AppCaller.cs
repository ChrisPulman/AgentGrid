// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Engine.Updates;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Node.Service;

/// <summary>Starts AgentGrid without its window, so that it shows the user a question of a task.</summary>
internal static class AppCaller
{
    /// <summary>Starts the program next to the clock.</summary>
    private const string Background = "--background";

    /// <summary>Starts a process that does not end with the job of the service.</summary>
    private const uint LeaveJob = 0x0100_0000;

    /// <summary>The number of fields of the window settings that Windows expects.</summary>
    private const int StartupFields = 13;

    /// <summary>The number of fields that Windows fills in for a new process.</summary>
    private const int InformationFields = 3;

    /// <summary>How long systemd may take.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(5);

    /// <summary>Starts the program that belongs to this node. A program that runs already takes the call and does nothing.</summary>
    /// <param name="program">The program folder.</param>
    /// <returns>Whether it has started.</returns>
    internal static bool Call(ProgramFolder program)
    {
        if (!program.HasApp)
        {
            // This computer has only the node. The question waits for a master.
            return false;
        }

        var path = Path.Combine(program.Location, ProgramFolder.AppName);
        if (OperatingSystem.IsWindows() && TryLeaveJob(path, program.Location))
        {
            return true;
        }

        if (OperatingSystem.IsLinux() && TrySystemd(path))
        {
            // The desktop tells systemd about the screen, which a node that started with the computer does not know.
            return true;
        }

        return TryStart(path, [Background]);
    }

    /// <summary>Starts a program.</summary>
    /// <param name="path">The program.</param>
    /// <param name="args">The command line.</param>
    /// <returns>Whether it has started.</returns>
    private static bool TryStart(string path, string[] args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path, args) { StartDetached = true });
            return process is not null;
        }
        catch (Win32Exception exception)
        {
            Trace.TraceError(exception.Message);
            return false;
        }
    }

    /// <summary>Lets the user's systemd start the program, outside the service of the node.</summary>
    /// <param name="path">The program.</param>
    /// <returns>Whether it has started.</returns>
    [SupportedOSPlatform("linux")]
    private static bool TrySystemd(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("systemd-run", ["--user", "--collect", "--quiet", path, Background]));
            return process is not null && process.WaitForExit(_patience) && process.WaitForExitStatus().ExitCode == 0;
        }
        catch (Win32Exception)
        {
            // This system works without systemd.
            return false;
        }
    }

    /// <summary>Starts the program outside the job of the service, so that it stays when the service stops.</summary>
    /// <param name="path">The program.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>Whether it has started. A job that does not allow this keeps the program inside.</returns>
    [SupportedOSPlatform("windows")]
    private static bool TryLeaveJob(string path, string folder)
    {
        Span<nint> startup = stackalloc nint[StartupFields];
        startup.Clear();
        startup[0] = StartupFields * nint.Size;
        Span<nint> information = stackalloc nint[InformationFields];
        information.Clear();
        var line = $"\"{path}\" {Background}\0".ToCharArray();
        if (!NativeMethods.CreateProcessW(null, ref line[0], 0, 0, inherit: false, LeaveJob, 0, folder, ref startup[0], ref information[0]))
        {
            Trace.TraceError(Marshal.GetLastPInvokeErrorMessage());
            return false;
        }

        using var process = new SafeProcessHandle(information[0], ownsHandle: true);
        using var thread = new SafeFileHandle(information[1], ownsHandle: true);
        return true;
    }
}
