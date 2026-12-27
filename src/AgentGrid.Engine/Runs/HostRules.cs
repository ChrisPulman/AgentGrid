// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Runs;

/// <summary>Tells agents what they may expect from the computer they work on. Nobody may be there to answer a question of the system.</summary>
internal static class HostRules
{
    /// <summary>The rules for an agent with the rights of an administrator.</summary>
    internal const string Administrator = """
        You run with the rights of an administrator, because the owner of this computer allows it. Windows does not ask before a change.
        Change the system only where the task needs it.
        """;

    /// <summary>The rules for an agent on Windows.</summary>
    internal const string Windows = """
        Nobody may be at this computer. You run without the rights of an administrator, and a question of Windows for them (User Account Control) would hold
        your work until somebody comes. Never start something that asks for them, such as Start-Process -Verb RunAs, sudo or an installer for all users.
        Look for a way without them first, such as an installation for the current user. When there is none, go on with everything else, and say at the end
        exactly what has to be done as administrator.
        """;

    /// <summary>The rules for an agent on Linux or a Mac.</summary>
    internal const string Unix = """
        Nobody may be at this computer. Never start something that waits for a password, such as sudo without -n. Look for a way without the rights of root
        first. When there is none, go on with everything else, and say at the end exactly what has to be done as root.
        """;

    /// <summary>Gets the rules for this computer.</summary>
    internal static string Current { get; } = Choose(OperatingSystem.IsWindows(), Environment.IsPrivilegedProcess);

    /// <summary>Finds the rules for a computer.</summary>
    /// <param name="isWindows">Whether it runs Windows.</param>
    /// <param name="isPrivileged">Whether agents have all rights there.</param>
    /// <returns>The rules, or an empty string when nothing can hold an agent.</returns>
    internal static string Choose(bool isWindows, bool isPrivileged) => (isWindows, isPrivileged) switch
    {
        (true, true) => Administrator,
        (true, false) => Windows,
        (false, true) => string.Empty,
        _ => Unix,
    };

    /// <summary>Adds the rules to the standing instructions of an agent.</summary>
    /// <param name="instructions">The instructions.</param>
    /// <returns>Both.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string AddTo(string instructions) => $"{instructions}\n\n{Current}".Trim();
}
