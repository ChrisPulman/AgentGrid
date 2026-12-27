// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine;

/// <summary>Preserves checkout identity across system folder aliases.</summary>
internal static class SystemPaths
{
    /// <summary>Normalizes macOS system aliases without following user-controlled storage links.</summary>
    /// <param name="path">An owner or project path.</param>
    /// <returns>The physical system prefix followed by the original path components.</returns>
    internal static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsMacOS())
        {
            var alias = full.StartsWith("/var/", StringComparison.Ordinal) ? "/var" : "/tmp";
            if (full.StartsWith($"{alias}/", StringComparison.Ordinal)
                && Directory.ResolveLinkTarget(alias, returnFinalTarget: true)?.FullName == $"/private{alias}")
            {
                return $"/private{full}";
            }
        }

        return full;
    }
}
