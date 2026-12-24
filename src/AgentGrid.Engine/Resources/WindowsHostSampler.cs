// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentGrid.Engine.Resources;

/// <summary>Reads the load of a Windows host.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsHostSampler : IHostSampler
{
    /// <summary>The 64-bit fields in the Windows MEMORYSTATUSEX structure, whose first field holds its size and the load.</summary>
    private const int MemoryFields = 8;

    /// <summary>The position of the physical memory.</summary>
    private const int TotalField = 1;

    /// <summary>The position of the free physical memory.</summary>
    private const int AvailableField = 2;

    /// <inheritdoc/>
    /// <exception cref="Win32Exception">Windows did not return the counters.</exception>
    public HostSample Read()
    {
        Span<ulong> memory = stackalloc ulong[MemoryFields];
        memory[0] = MemoryFields * sizeof(ulong);
        if (!GetSystemTimes(out var idle, out var kernel, out var user) || !GlobalMemoryStatusEx(ref memory[0]))
        {
            throw new Win32Exception();
        }

        // Windows counts idle time as part of kernel time.
        return new(idle, kernel + user, (long)memory[TotalField], (long)memory[AvailableField]);
    }

    /// <summary>Reads the processor times since start.</summary>
    /// <param name="idle">The idle time.</param>
    /// <param name="kernel">The kernel time, including idle time.</param>
    /// <param name="user">The user time.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    /// <summary>Reads the memory in use.</summary>
    /// <param name="status">The first of eight fields. Its lower half holds the size of them all.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref ulong status);
}
