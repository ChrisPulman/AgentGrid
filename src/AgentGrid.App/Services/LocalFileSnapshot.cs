// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Reads a bounded local file after checking every existing path component.</summary>
internal static class LocalFileSnapshot
{
    /// <summary>Reads one regular file without following a selected or ancestor link.</summary>
    /// <param name="path">The selected file.</param>
    /// <param name="maximumBytes">The maximum snapshot size.</param>
    /// <returns>The immutable bytes read from the opened stream.</returns>
    /// <exception cref="IOException">The path is linked, irregular or exceeds the limit.</exception>
    internal static byte[] Read(string path, int maximumBytes)
    {
        var full = Validate(path);
        using var source = File.OpenRead(full);
        _ = Validate(full);
        var length = source.Length;
        if (length > maximumBytes)
        {
            throw new IOException("The selected file exceeds the local snapshot limit. The current draft is preserved.");
        }

        var content = new byte[checked((int)length)];
        source.ReadExactly(content);
        return content;
    }

    /// <summary>Rejects links from the selected file through its directory ancestors.</summary>
    /// <param name="path">The selected file.</param>
    /// <returns>The normalized local path.</returns>
    /// <exception cref="IOException">A link or directory is selected.</exception>
    internal static string Validate(string path)
    {
        var full = StoragePath.FullName(path);
        if ((File.GetAttributes(full) & FileAttributes.Directory) != 0)
        {
            throw new IOException("Select a regular file. Directories cannot be included as file content.");
        }

        var current = full;
        while (current is not null)
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Linked files and directories cannot be included as file content.");
            }

            current = Path.GetDirectoryName(current);
        }

        return full;
    }
}
