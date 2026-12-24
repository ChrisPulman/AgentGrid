// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentGrid.Node.Service;

/// <summary>Tells the owner of the computer in the Windows event log what keeps the node from running.</summary>
[SupportedOSPlatform("windows")]
internal static class ServiceLog
{
    /// <summary>The name the entries have in the event log.</summary>
    private const string Source = "AgentGridNode";

    /// <summary>The entry is a warning.</summary>
    private const ushort Warning = 2;

    /// <summary>Adds a warning to the application log.</summary>
    /// <param name="message">What happened.</param>
    internal static void Warn(string message)
    {
        var log = NativeMethods.RegisterEventSourceW(null, Source);
        if (log == 0)
        {
            return;
        }

        var text = Marshal.StringToHGlobalUni(message);
        try
        {
            _ = NativeMethods.ReportEventW(log, Warning, 0, 1, 0, 1, 0, in text, 0);
        }
        finally
        {
            Marshal.FreeHGlobal(text);
            _ = NativeMethods.DeregisterEventSource(log);
        }
    }
}
