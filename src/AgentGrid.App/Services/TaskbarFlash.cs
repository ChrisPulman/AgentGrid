// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace AgentGrid.App.Services;

/// <summary>Lets the button of a window in the Windows taskbar flash until the user opens the window.</summary>
[SupportedOSPlatform("windows")]
internal static partial class TaskbarFlash
{
    /// <summary>Flashes the button, and goes on until the window is in front.</summary>
    private const long Flags = 0x0002 | 0x000C;

    /// <summary>Flashes without an end.</summary>
    private const long Endless = 0xFFFF_FFFFL << 32;

    /// <summary>The bytes of the structure on a 64-bit system, which is all that AgentGrid runs on.</summary>
    private const long Size = 32;

    /// <summary>Starts to flash.</summary>
    /// <param name="window">The window.</param>
    internal static void Start(Window window)
    {
        if (window.TryGetPlatformHandle() is not { } handle)
        {
            return;
        }

        // The structure of Windows: its size, the window, the flags with the number of flashes, and the usual time between them.
        ReadOnlySpan<long> request = [Size, handle.Handle, Endless | Flags, 0];
        _ = FlashWindowEx(in request[0]);
    }

    /// <summary>Flashes a window.</summary>
    /// <param name="request">How to do it.</param>
    /// <returns>Whether the window was in front before.</returns>
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(in long request);
}
