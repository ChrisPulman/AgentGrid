// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Reads bounded text references from the selected host's project without following links or ignored paths.</summary>
internal static class ReferenceFiles
{
    /// <summary>The most matching paths to send to the composer.</summary>
    private const int MaxMatches = 200;

    /// <summary>The most bytes to include in a file preview.</summary>
    private const int MaxBytes = 256 * 1024;

    /// <summary>Characters that cannot name one component on this host.</summary>
    private static readonly char[] _invalidName = Path.GetInvalidFileNameChars();

    /// <summary>The decoder rejects invalid text rather than changing the selected source.</summary>
    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Finds tracked and untracked files, including the user's current working changes.</summary>
    /// <param name="folder">The selected project folder.</param>
    /// <param name="search">A fragment of its relative path.</param>
    /// <param name="cancellationToken">Stops the lookup.</param>
    /// <returns>Relative file paths.</returns>
    internal static async Task<ProjectAnswer> SearchAsync(string folder, string search, CancellationToken cancellationToken)
    {
        CheckRoot(folder);
        var listed = await Git.ReadAsync(folder, ["ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", "."], cancellationToken).ConfigureAwait(false);
        var ignored = await Git.ReadAsync(folder, ["ls-files", "--cached", "--ignored", "--exclude-standard", "-z", "--", "."], cancellationToken).ConfigureAwait(false);
        var excluded = new HashSet<string>(ignored.Split('\0', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in listed.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!excluded.Contains(path) && path.Contains(search, StringComparison.OrdinalIgnoreCase) && IsAvailable(folder, path))
            {
                _ = names.Add(path);
            }
        }

        var entries = new List<FolderEntry>();
        foreach (var path in names)
        {
            entries.Add(new(path, path, IsRepository: false));
            if (entries.Count == MaxMatches)
            {
                break;
            }
        }

        return new() { Folder = folder, Entries = [.. entries] };
    }

    /// <summary>Reads the current file for preview and stale-selection checks.</summary>
    /// <param name="folder">The selected project folder.</param>
    /// <param name="name">A relative file path.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The unmodified UTF8 text.</returns>
    /// <exception cref="InvalidOperationException">The path or content cannot be safely shared.</exception>
    internal static async Task<ProjectAnswer> ReadAsync(string folder, string name, CancellationToken cancellationToken)
    {
        CheckRoot(folder);
        var path = Resolve(folder, name);
        var ignored = await Git.RunAsync(folder, ["check-ignore", "--no-index", "--quiet", "--", name], cancellationToken).ConfigureAwait(false);
        if (ignored.Code == 0)
        {
            throw new InvalidOperationException("This file is ignored by Git and cannot be referenced.");
        }

        if (ignored.Code != 1)
        {
            _ = ignored.Require();
        }

        await using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.Asynchronous,
        });
        var bytes = new byte[MaxBytes + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (count > MaxBytes)
        {
            throw new InvalidOperationException("Choose a UTF8 text file of at most 256 KiB.");
        }

        var text = _utf8.GetString(bytes, 0, count);
        if (text.Contains('\0'))
        {
            throw new InvalidOperationException("Binary files cannot be used as text references. Attach the file instead.");
        }

        return new() { Folder = folder, Text = text.StartsWith('\uFEFF') ? text[1..] : text };
    }

    /// <summary>Checks a candidate without letting one inaccessible file prevent searching the project.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="name">The relative path.</param>
    /// <returns>Whether the current file is available.</returns>
    private static bool IsAvailable(string folder, string name)
    {
        try
        {
            return File.Exists(Resolve(folder, name));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Rejects traversal, repository metadata and links in every path component.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="name">The relative path.</param>
    /// <returns>The full file path inside that folder.</returns>
    /// <exception cref="InvalidOperationException">The path could leave the selected project.</exception>
    private static string Resolve(string folder, string name)
    {
        if (Path.IsPathRooted(name) || name.Length == 0 || name.Contains(':') || name.Contains('\\'))
        {
            throw new InvalidOperationException("Choose a relative file path inside the selected project.");
        }

        var path = folder;
        foreach (var part in name.Split('/'))
        {
            if (!IsComponent(part))
            {
                throw new InvalidOperationException("Repository metadata and paths outside the project cannot be referenced.");
            }

            path = Path.Combine(path, part);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Linked files and folders cannot be referenced.");
            }
        }

        return path;
    }

    /// <summary>Checks one component without platform path normalization.</summary>
    /// <param name="part">The component.</param>
    /// <returns>Whether it names ordinary project content.</returns>
    private static bool IsComponent(string part) => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' ')
        && part.IndexOfAny(_invalidName) < 0 && !part.Equals(".git", StringComparison.OrdinalIgnoreCase)
        && !part.Equals(".hg", StringComparison.OrdinalIgnoreCase) && !part.Equals(".svn", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks the selected folder before reading any project file.</summary>
    /// <param name="folder">The selected project folder.</param>
    /// <exception cref="InvalidOperationException">The selected project itself is a link.</exception>
    private static void CheckRoot(string folder)
    {
        if ((new DirectoryInfo(folder).Attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Choose a project folder reached without symbolic links.");
        }
    }
}
