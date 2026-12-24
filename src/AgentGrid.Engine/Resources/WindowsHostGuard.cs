// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentGrid.Engine.Resources;

/// <summary>Keeps Windows awake. Windows lets only a program with a window hold back a shutdown, so the desktop application does that.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsHostGuard : IHostGuard
{
    /// <summary>Says that the reason is a plain text. The number belongs in the upper half of its field.</summary>
    private const long PlainText = 1L << 32;

    /// <summary>Asks Windows not to sleep.</summary>
    private const int SystemRequired = 1;

    /// <summary>The library with the power calls.</summary>
    private const string Kernel = "kernel32.dll";

    /// <summary>The wish. It has a reference count that is one while the host is held.</summary>
    private readonly SafeFileHandle _request = CreateRequest();

    /// <inheritdoc/>
    public bool IsHeld { get; private set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        Hold(HostNeeds.None);
        _request.Dispose();
    }

    /// <inheritdoc/>
    public void Hold(HostNeeds needs)
    {
        var isNeeded = (needs & HostNeeds.Awake) != 0;
        if (isNeeded == IsHeld || _request.IsInvalid)
        {
            return;
        }

        IsHeld = isNeeded ? PowerSetRequest(_request, SystemRequired) : !PowerClearRequest(_request, SystemRequired);
    }

    /// <summary>Creates the wish with the reason that Windows shows for it.</summary>
    /// <returns>The wish.</returns>
    private static SafeFileHandle CreateRequest()
    {
        var reason = Marshal.StringToHGlobalUni(HostGuard.Reason);
        try
        {
            Span<nint> context = [unchecked((nint)PlainText), reason, 0, 0];
            return PowerCreateRequest(ref context[0]);
        }
        finally
        {
            Marshal.FreeHGlobal(reason);
        }
    }

    /// <summary>Creates a wish.</summary>
    /// <param name="context">The first of four fields with the reason.</param>
    /// <returns>The wish.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle PowerCreateRequest(ref nint context);

    /// <summary>Turns a wish on.</summary>
    /// <param name="request">The wish.</param>
    /// <param name="type">What is wished.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerSetRequest(SafeFileHandle request, int type);

    /// <summary>Turns a wish off.</summary>
    /// <param name="request">The wish.</param>
    /// <param name="type">What was wished.</param>
    /// <returns>Whether the call succeeded.</returns>
    [LibraryImport(Kernel, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerClearRequest(SafeFileHandle request, int type);
}
