// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace AgentGrid.App.Services;

/// <summary>Checks an exported workspace using the originating node's runtime, without resolving it on the Master.</summary>
internal static class SessionWorkspace
{
    /// <summary>Characters outside ordinary Windows path components.</summary>
    private static readonly SearchValues<char> _invalid = SearchValues.Create(":?*\"<>|\0");

    /// <summary>Compares absolute workspace names without following links or collapsing traversal.</summary>
    /// <param name="runtime">The original node's runtime identifier.</param>
    /// <param name="project">The configured project folder on that node.</param>
    /// <param name="exported">The original workspace recorded by the CLI.</param>
    /// <returns>Whether the session belongs to that configured workspace.</returns>
    internal static bool Matches(string runtime, string project, string exported) =>
        runtime.StartsWith("win-", StringComparison.OrdinalIgnoreCase)
            ? WindowsName(project) is { } expected && WindowsName(exported) is { } actual && string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)
            : project.StartsWith('/') && exported.StartsWith('/') && project.TrimEnd('/') == exported.TrimEnd('/');

    /// <summary>Accepts ordinary absolute drive or share paths and their unambiguous extended forms.</summary>
    /// <param name="path">A Windows workspace.</param>
    /// <returns>The name or null for unsupported device and relative names.</returns>
    private static string? WindowsName(string path)
    {
        const string extended = @"\\?\";
        const string unc = @"\\?\UNC\";
        var name = path.Replace('/', '\\');
        if (name.StartsWith(unc, StringComparison.OrdinalIgnoreCase))
        {
            name = @"\\" + name[unc.Length..];
        }
        else if (name.StartsWith(extended, StringComparison.Ordinal))
        {
            name = name[extended.Length..];
        }

        return OrdinaryName(name);
    }

    /// <summary>Checks the drive or share root after processing the namespace prefix.</summary>
    /// <param name="name">The unprefixed path.</param>
    /// <returns>A comparable absolute name or null.</returns>
    private static string? OrdinaryName(string name)
    {
        const int shareRoot = 2;
        const int driveRoot = 3;
        var drive = name.Length >= driveRoot && char.IsAsciiLetter(name[0]) && name.AsSpan(1).StartsWith(@":\", StringComparison.Ordinal);
        if (!drive && !name.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var parts = name[(drive ? driveRoot : shareRoot)..].TrimEnd('\\');
        if (!drive && !parts.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        return parts.Length > 0 && !ValidParts(parts) ? null : name.TrimEnd('\\');
    }

    /// <summary>Rejects segments with ambiguous Win32 spelling or a device namespace.</summary>
    /// <param name="parts">Components after the drive or share prefix.</param>
    /// <returns>Whether every component has an ordinary spelling.</returns>
    private static bool ValidParts(string parts)
    {
        foreach (var part in parts.Split('\\'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.AsSpan().ContainsAny(_invalid))
            {
                return false;
            }
        }

        return true;
    }
}
