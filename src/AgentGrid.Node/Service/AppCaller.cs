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

    /// <summary>Starts a process with a list of further settings.</summary>
    private const uint HasSettings = 0x0008_0000;

    /// <summary>The right to be the parent of a new process.</summary>
    private const uint CreateChildren = 0x0080;

    /// <summary>The setting that names the parent of a new process.</summary>
    private const nint ParentSetting = 0x0002_0000;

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
        if (OperatingSystem.IsWindows() && TryStartBesideNode(path, program.Location))
        {
            return true;
        }

        if (OperatingSystem.IsLinux() && TrySystemd(path))
        {
            // The desktop tells systemd about the screen, which a node that started with the computer does not know.
            return true;
        }

        // The window of the user must not get the rights of an administrator from the node.
        return !(OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess) && TryStart(path, [Background]);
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

    /// <summary>Starts the program so that it stays when the service stops, and with the usual rights of the user.</summary>
    /// <param name="path">The program.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>Whether it has started.</returns>
    [SupportedOSPlatform("windows")]
    private static bool TryStartBesideNode(string path, string folder) =>
        TryStartFromDesktop(path, folder) || (!Environment.IsPrivilegedProcess && TryCreate(path, folder, LeaveJob, 0));

    /// <summary>Starts the program as if the user had clicked on it: with the rights of the desktop, and outside the job of the service.</summary>
    /// <param name="path">The program.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>Whether it has started. There may be no desktop.</returns>
    [SupportedOSPlatform("windows")]
    private static bool TryStartFromDesktop(string path, string folder)
    {
        if (NativeMethods.GetWindowThreadProcessId(NativeMethods.GetShellWindow(), out var number) == 0)
        {
            return false;
        }

        var desktop = NativeMethods.OpenProcess(CreateChildren, inherit: false, number);
        if (desktop == 0)
        {
            return false;
        }

        try
        {
            return TryStartFrom(desktop, path, folder);
        }
        finally
        {
            _ = NativeMethods.CloseHandle(desktop);
        }
    }

    /// <summary>Starts the program as a child of another process.</summary>
    /// <param name="parent">That process.</param>
    /// <param name="path">The program.</param>
    /// <param name="folder">Its folder.</param>
    /// <returns>Whether it has started.</returns>
    [SupportedOSPlatform("windows")]
    private static bool TryStartFrom(nint parent, string path, string folder)
    {
        nint size = 0;
        _ = NativeMethods.InitializeProcThreadAttributeList(0, 1, 0, ref size);

        // The list keeps the address of the parent, so both need a fixed place.
        var memory = Marshal.AllocHGlobal(size + nint.Size);
        var list = memory + nint.Size;
        Marshal.WriteIntPtr(memory, parent);
        var isReady = size > 0 && NativeMethods.InitializeProcThreadAttributeList(list, 1, 0, ref size);
        try
        {
            return isReady && NativeMethods.UpdateProcThreadAttribute(list, 0, ParentSetting, memory, nint.Size, 0, 0) && TryCreate(path, folder, HasSettings, list);
        }
        finally
        {
            if (isReady)
            {
                NativeMethods.DeleteProcThreadAttributeList(list);
            }

            Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>Starts the program with settings that .NET does not know.</summary>
    /// <param name="path">The program.</param>
    /// <param name="folder">Its folder.</param>
    /// <param name="flags">How to start it.</param>
    /// <param name="settings">The list of settings, or zero.</param>
    /// <returns>Whether it has started.</returns>
    [SupportedOSPlatform("windows")]
    private static bool TryCreate(string path, string folder, uint flags, nint settings)
    {
        Span<nint> startup = stackalloc nint[StartupFields + 1];
        startup.Clear();
        startup[0] = (StartupFields + (settings == 0 ? 0 : 1)) * nint.Size;
        startup[StartupFields] = settings;
        Span<nint> information = stackalloc nint[InformationFields];
        information.Clear();
        var line = $"\"{path}\" {Background}\0".ToCharArray();
        if (!NativeMethods.CreateProcessW(null, ref line[0], 0, 0, inherit: false, flags, 0, folder, ref startup[0], ref information[0]))
        {
            Trace.TraceError(Marshal.GetLastPInvokeErrorMessage());
            return false;
        }

        using var process = new SafeProcessHandle(information[0], ownsHandle: true);
        using var thread = new SafeFileHandle(information[1], ownsHandle: true);
        return true;
    }
}
