// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Stores explicit node owner approval for test device access.</summary>
internal static class DeviceGrants
{
    /// <summary>Private device consent directory.</summary>
    private const string FolderName = "test-device-consents";

    /// <summary>Serializes local writers.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Grants or revokes device use for one live paired identity.</summary>
    /// <param name="node">Existing node folder.</param>
    /// <param name="masterName">Unique paired name, or empty for local use.</param>
    /// <param name="allowed">Whether access is approved.</param>
    internal static void Set(string node, string masterName, bool allowed)
    {
        node = PreviewGrants.Folder(node, nameof(node));
        var hash = PreviewGrants.MasterHash(node, masterName);
        var directory = Path.Combine(node, FolderName);
        PrivateFile.CreateFolder(directory);
        directory = PreviewGrants.Folder(directory, nameof(node));
        var path = Path.Combine(directory, hash);
        var lockPath = $"{path}.lock";
        lock (_gate)
        {
            PreviewGrants.CheckFile(path);
            PreviewGrants.CheckFile(lockPath);
            _ = PrivateFile.TryCreate(lockPath, []);
            using var fileLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            PrivateFile.Write(path, allowed ? "1\nallow\n"u8.ToArray() : "1\nrevoke\n"u8.ToArray());
        }
    }

    /// <summary>Checks explicit consent and current pairing on every use.</summary>
    /// <param name="node">Existing node folder.</param>
    /// <param name="hash">Authenticated identity hash.</param>
    /// <returns>Whether device access remains approved.</returns>
    internal static bool Allows(string node, string hash)
    {
        try
        {
            node = PreviewGrants.Folder(node, nameof(node));
            if (!PreviewGrants.IsPaired(node, hash))
            {
                return false;
            }

            var directory = PreviewGrants.Folder(Path.Combine(node, FolderName), nameof(node));
            var path = Path.Combine(directory, hash);
            PreviewGrants.CheckFile(path);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            const int length = 8;
            if (file.Length != length)
            {
                return false;
            }

            Span<byte> content = stackalloc byte[length];
            file.ReadExactly(content);
            return content.SequenceEqual("1\nallow\n"u8);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}
