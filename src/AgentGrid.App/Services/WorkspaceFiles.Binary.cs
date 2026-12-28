// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services;

/// <summary>Reads bounded binary workspace assets for local preview.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>The largest locally previewed binary file.</summary>
    private const int MaximumPreviewBytes = 16 * 1_024 * 1_024;

    /// <summary>Extensions supported by the workspace's local preview surfaces.</summary>
    private static readonly HashSet<string> _previewExtensions =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".pdf", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".mp4", ".webm", ".mp3", ".wav", ".ogg",
    ];

    /// <summary>Checks whether a file name has a supported binary preview extension.</summary>
    /// <param name="path">The file name or project-relative path.</param>
    /// <returns>Whether a binary preview is supported.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsBinaryPreview(string path) => _previewExtensions.Contains(Path.GetExtension(path));

    /// <summary>Reads a bounded preview asset from an existing unlinked project path.</summary>
    /// <param name="root">The selected local project directory.</param>
    /// <param name="relative">The project-relative asset path.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>The bytes for local preview.</returns>
    /// <exception cref="IOException">The asset is missing, unsafe, unsupported, oversized or changed while read.</exception>
    internal static async Task<byte[]> ReadPreviewAsync(string root, string relative, CancellationToken token)
    {
        try
        {
            if (string.IsNullOrEmpty(relative) || !IsBinaryPreview(relative))
            {
                throw new IOException("Choose a supported local preview asset.");
            }

            token.ThrowIfCancellationRequested();
            var path = ExplorerPath(root, relative, directory: false, mustExist: true);
            CheckAncestors(path);
            await using var stream = new FileStream(path, new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous });
            CheckAncestors(path);
            var length = stream.Length;
            if (length > MaximumPreviewBytes)
            {
                throw new IOException("Choose a preview asset of at most 16 MiB.");
            }

            var bytes = new byte[checked((int)length)];
            await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            if (stream.Length != length)
            {
                throw new IOException("The preview asset changed while it was being read.");
            }

            return bytes;
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The workspace asset could not be previewed safely.", exception);
        }
    }
}
