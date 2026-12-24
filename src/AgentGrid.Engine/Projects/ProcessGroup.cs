// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Engine.Projects;

/// <summary>
/// Runs a program and stops it together with everything it has started.
/// Windows does not tell which program has started another one when a program in between has ended, so there they share a job.
/// </summary>
internal sealed partial class ProcessGroup : IDisposable
{
    /// <summary>The library with the job calls.</summary>
    private const string Kernel = "kernel32.dll";

    /// <summary>The job, or <see langword="null"/> on a system that can follow the programs without one.</summary>
    private readonly SafeFileHandle? _job;

    /// <summary>Initializes a new instance of the <see cref="ProcessGroup"/> class.</summary>
    /// <param name="process">The program.</param>
    /// <param name="job">The job that it runs in.</param>
    private ProcessGroup(Process process, SafeFileHandle? job)
    {
        Process = process;
        _job = job;
    }

    /// <summary>Gets the program.</summary>
    internal Process Process { get; }

    /// <summary>Forgets the program. It goes on when it is still running.</summary>
    public void Dispose()
    {
        Process.Dispose();
        _job?.Dispose();
    }

    /// <summary>Starts a program.</summary>
    /// <param name="start">The program.</param>
    /// <returns>The running program.</returns>
    /// <exception cref="Win32Exception">The program cannot be started.</exception>
    internal static ProcessGroup Start(ProcessStartInfo start) =>
        OperatingSystem.IsWindows() ? Start(start, CreateJobObjectW(0, 0)) : new(Process.Start(start)!, null);

    /// <summary>Stops the program and everything it has started.</summary>
    internal void Stop()
    {
        // What a program from the Microsoft Store starts, such as winget, is outside the job. So the connections that are still known come first.
        StopTree();
        if (_job is not null && OperatingSystem.IsWindows())
        {
            _ = TerminateJobObject(_job, 1);
        }
    }

    /// <summary>Stops the program and what it has started, as far as the system still knows that.</summary>
    internal void StopTree()
    {
        try
        {
            Process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // The program has already ended.
            Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Starts a program in a job.</summary>
    /// <param name="start">The program.</param>
    /// <param name="job">The job.</param>
    /// <returns>The running program.</returns>
    /// <exception cref="Win32Exception">The program cannot be started.</exception>
    [SupportedOSPlatform("windows")]
    private static ProcessGroup Start(ProcessStartInfo start, SafeFileHandle job)
    {
        Process? process = null;
        try
        {
            // The program waits until it is in the job, so nothing that it starts can be outside. The job must not let programs leave:
            // Git Bash would start every Windows program outside. When Windows refuses the job, the program runs without one.
            start.StartSuspended = true;
            process = Process.Start(start)!;
            var isInside = !job.IsInvalid && AssignProcessToJobObject(job, process.SafeHandle);
            process.SafeHandle.Resume();
            if (isInside)
            {
                return new(process, job);
            }

            job.Dispose();
            return new(process, null);
        }
        catch
        {
            process?.Kill();
            process?.Dispose();
            job.Dispose();
            throw;
        }
    }

    /// <summary>Creates a job.</summary>
    /// <param name="attributes">Zero for the default security.</param>
    /// <param name="name">Zero, because nobody else needs it.</param>
    /// <returns>The job.</returns>
    [LibraryImport(Kernel)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [SupportedOSPlatform("windows")]
    private static partial SafeFileHandle CreateJobObjectW(nint attributes, nint name);

    /// <summary>Adds a program to a job.</summary>
    /// <param name="job">The job.</param>
    /// <param name="process">The program.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [SupportedOSPlatform("windows")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    /// <summary>Stops every program in a job.</summary>
    /// <param name="job">The job.</param>
    /// <param name="status">The exit code that the programs get.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [SupportedOSPlatform("windows")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateJobObject(SafeFileHandle job, uint status);
}
