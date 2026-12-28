// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Security;

/// <summary>Normalizes macOS system paths before validating all storage ancestors.</summary>
internal static class StoragePath
{
    /// <summary>Expands only the two system aliases when they point to their expected destinations.</summary>
    /// <param name="path">A storage path.</param>
    /// <returns>The absolute path with all user-controlled links left for validation.</returns>
    internal static string FullName(string path)
    {
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsMacOS())
        {
            return full;
        }

        var end = full.IndexOf('/', 1);
        var root = end < 0 ? full : full[..end];
        if (root is not ("/var" or "/tmp"))
        {
            return full;
        }

        var target = Directory.ResolveLinkTarget(root, returnFinalTarget: false);
        return target?.FullName == $"/private{root}" ? $"/private{full}" : full;
    }
}
