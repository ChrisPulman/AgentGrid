// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentGrid.Engine.Resources;
using Avalonia.Controls;

namespace AgentGrid.App.Services;

/// <summary>Holds back a shutdown of Windows while agents work. Windows shows the reason and lets the user decide.</summary>
[SupportedOSPlatform("windows")]
internal static partial class ShutdownHold
{
    /// <summary>Windows asks whether it may end the session.</summary>
    private const uint QueryEndSession = 0x0011;

    /// <summary>Windows ends the session in any case.</summary>
    private const nint Critical = 0x4000_0000;

    /// <summary>The library with the window calls.</summary>
    private const string Windows = "user32.dll";

    /// <summary>Lets a window answer Windows.</summary>
    /// <param name="window">The window. Windows only listens to programs that have a visible one.</param>
    /// <param name="isNeeded">Tells whether agents work.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Attach(TopLevel window, Func<bool> isNeeded) =>
        Win32Properties.AddWndProcHookCallback(window, (nint handle, uint message, nint reserved, nint kind, ref bool isHandled) =>
        {
            if (message != QueryEndSession)
            {
                return 0;
            }

            // Tasks are always saved, so an idle AgentGrid never stands in the way.
            isHandled = true;
            _ = ShutdownBlockReasonDestroy(handle);
            return (kind & Critical) != 0 || !isNeeded() || !ShutdownBlockReasonCreate(handle, HostGuard.Reason) ? 1 : 0;
        });

    /// <summary>Tells Windows why it should not end the session.</summary>
    /// <param name="window">The window.</param>
    /// <param name="reason">The reason.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Windows, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonCreate(nint window, string reason);

    /// <summary>Takes the reason back.</summary>
    /// <param name="window">The window.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Windows)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShutdownBlockReasonDestroy(nint window);
}
