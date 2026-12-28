// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AgentGrid.Engine.Projects;

/// <summary>Runs unattended Git operations without requiring a desktop or a credential prompt.</summary>
internal static partial class GitInteraction
{
    /// <summary>Windows returns critical errors to the process instead of waiting for a dialog.</summary>
    private const uint FailCriticalErrors = 1;

    /// <summary>Do not invoke the Windows general protection fault dialog.</summary>
    private const uint NoFaultDialog = 2;

    /// <summary>Return file-open errors directly.</summary>
    private const uint NoFileDialog = 0x8000;

    /// <summary>Sets the inherited Windows process mode once at entry, before starting any providers.</summary>
    internal static void Initialize()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = NativeMethods.SetErrorMode(NativeMethods.GetErrorMode() | FailCriticalErrors | NoFaultDialog | NoFileDialog);
        }
    }

    /// <summary>Configures only the child environment. An empty askpass overrides configured graphical prompts.</summary>
    /// <param name="start">A Git command or provider that can start Git.</param>
    /// <param name="catalogCheck">Whether to prohibit background Git transports during catalog queries.</param>
    internal static void Configure(ProcessStartInfo start, bool catalogCheck = false)
    {
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_ASKPASS"] = string.Empty;
        start.Environment["SSH_ASKPASS_REQUIRE"] = "never";
        _ = start.Environment.Remove("SSH_ASKPASS");
        start.Environment["GCM_INTERACTIVE"] = "never";
        start.Environment["GH_PROMPT_DISABLED"] = "1";
        if (catalogCheck)
        {
            // Account and model discovery do not need Git transports. Block the helper before it can start.
            start.Environment["GIT_ALLOW_PROTOCOL"] = string.Empty;
        }
    }

    /// <summary>Windows error mode entry points.</summary>
    private static partial class NativeMethods
    {
        /// <summary>Reads the current process error mode.</summary>
        /// <returns>The current flags.</returns>
        [LibraryImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [SupportedOSPlatform("windows")]
        internal static partial uint GetErrorMode();

        /// <summary>Sets this process's error handling flags for inheritance by children.</summary>
        /// <param name="mode">The combined flags.</param>
        /// <returns>The previous mode.</returns>
        [LibraryImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [SupportedOSPlatform("windows")]
        internal static partial uint SetErrorMode(uint mode);
    }
}
