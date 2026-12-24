// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Reflection;

namespace AgentGrid.Core.Updates;

/// <summary>Knows which version of AgentGrid this is.</summary>
internal static class ProgramVersion
{
    /// <summary>Gets the version of this program and how it was built.</summary>
    public static string Current { get; } =
        typeof(ProgramVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    /// <summary>Gets the version without the part that says how it was built.</summary>
    /// <param name="version">The version.</param>
    /// <returns>What people read.</returns>
    internal static string Shorten(string version)
    {
        var build = version.IndexOf('+', StringComparison.Ordinal);
        return build < 0 ? version : version[..build];
    }
}
