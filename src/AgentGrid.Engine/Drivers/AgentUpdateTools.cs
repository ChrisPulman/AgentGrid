// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Drivers;

/// <summary>Holds what the search for newer versions needs from this machine.</summary>
/// <param name="Find">Finds a program.</param>
/// <param name="Ask">Runs a package manager and returns what it writes.</param>
/// <param name="Load">Loads a small text of an agent's maker.</param>
/// <param name="CanWrite">Checks whether this user may change the files in a folder.</param>
internal sealed partial record AgentUpdateTools(
    Func<string, string?> Find,
    Func<ProcessStartInfo, CancellationToken, Task<string>> Ask,
    Func<Uri, CancellationToken, Task<string>> Load,
    Func<string, bool> CanWrite)
{
    /// <summary>The question whether a folder can be changed.</summary>
    private const int WriteAccess = 2;

    /// <summary>Gets the tools of this machine.</summary>
    public static AgentUpdateTools Local { get; } = new(AgentLocator.FindProgram, AskAsync, PackageInstaller.LoadAsync, IsWritable);

    /// <summary>Runs a package manager. How it ends does not matter, because some say with an error that there is something newer.</summary>
    /// <param name="start">The program and its arguments.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>What it writes.</returns>
    private static async Task<string> AskAsync(ProcessStartInfo start, CancellationToken cancellationToken) =>
        (await ToolProcess.RunAsync(start, cancellationToken).ConfigureAwait(false)).Output;

    /// <summary>Checks whether this user may change the files in a folder. On Windows only the updater itself finds out.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>Whether this user may.</returns>
    private static bool IsWritable(string folder) => OperatingSystem.IsWindows() || Access(folder, WriteAccess) == 0;

    /// <summary>Asks the operating system what this user may do with a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="mode">What to do.</param>
    /// <returns>Zero when it is allowed.</returns>
    [LibraryImport("libc", EntryPoint = "access", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Access(string path, int mode);
}
