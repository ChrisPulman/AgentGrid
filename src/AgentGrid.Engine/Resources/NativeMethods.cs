// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentGrid.Engine.Resources;

/// <summary>Declares the macOS kernel calls.</summary>
[SupportedOSPlatform("macos")]
internal static partial class NativeMethods
{
    /// <summary>The library that exports the kernel calls.</summary>
    private const string SystemLibrary = "libSystem.dylib";

    /// <summary>Gets the port that identifies this host.</summary>
    /// <returns>The port.</returns>
    [LibraryImport(SystemLibrary, EntryPoint = "mach_host_self")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial uint GetHost();

    /// <summary>Reads 32-bit host statistics.</summary>
    /// <param name="host">The host port.</param>
    /// <param name="flavor">The statistics to read.</param>
    /// <param name="data">The first counter to fill.</param>
    /// <param name="count">The room, and then the number of counters filled.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(SystemLibrary, EntryPoint = "host_statistics")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int ReadStatistics(uint host, int flavor, ref uint data, ref uint count);

    /// <summary>Reads 64-bit host statistics.</summary>
    /// <param name="host">The host port.</param>
    /// <param name="flavor">The statistics to read.</param>
    /// <param name="data">The first counter to fill.</param>
    /// <param name="count">The room, and then the number of counters filled.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(SystemLibrary, EntryPoint = "host_statistics64")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int ReadStatistics64(uint host, int flavor, ref uint data, ref uint count);

    /// <summary>Reads a kernel setting.</summary>
    /// <param name="name">The setting.</param>
    /// <param name="value">The value.</param>
    /// <param name="size">The size of the value.</param>
    /// <param name="newValue">Not used.</param>
    /// <param name="newSize">Zero, because nothing is written.</param>
    /// <returns>Zero on success.</returns>
    [LibraryImport(SystemLibrary, EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static partial int ReadSetting(string name, out long value, ref nuint size, nint newValue, nuint newSize);
}
