// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Lists and changes safe project entries for the workspace explorer.</summary>
internal static partial class WorkspaceFiles
{
    /// <summary>Lists one directory of editable project entries without following links.</summary>
    /// <param name="root">The selected local project.</param>
    /// <param name="relativeFolder">A project-relative directory, or empty for the root.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <returns>Sorted project-relative paths, with a trailing slash for directories.</returns>
    /// <exception cref="IOException">The directory is missing or unsafe.</exception>
    internal static async Task<string[]> ListAsync(string root, string relativeFolder, CancellationToken token)
    {
        try
        {
            return await Task.Run(() => ListFolder(root, relativeFolder, token), token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The workspace directory could not be listed safely.", exception);
        }
    }

    /// <summary>Creates an empty file or directory inside an authorized workspace.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The new project-relative path without a trailing separator.</param>
    /// <param name="directory">Whether to create a directory.</param>
    /// <param name="authorized">Checks the current edit permission.</param>
    /// <param name="token">Stops before the create commits.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="IOException">The path, permission or current filesystem state is unsafe.</exception>
    internal static async Task CreateAsync(string root, string relative, bool directory, Func<bool> authorized, CancellationToken token)
    {
        await _saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            RequireEdit(authorized, token);
            if (!directory && !IsTextName(Path.GetFileName(relative)))
            {
                throw new IOException("Create an editable text document or directory.");
            }

            var path = ExplorerPath(root, relative, directory, mustExist: false);
            var parent = Path.GetDirectoryName(path)!;
            CheckWritable(parent);
            RequireEdit(authorized, token);
            _ = ExplorerPath(root, relative, directory, mustExist: false);
            CheckWritable(parent);
            if (directory)
            {
                CreateDirectory(root, relative, path, authorized, token);
            }
            else
            {
                await using var created = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The workspace entry could not be created safely.", exception);
        }
        finally
        {
            _ = _saving.Release();
        }
    }

    /// <summary>Moves or renames an existing file or directory without overwriting a destination.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="source">The existing project-relative path.</param>
    /// <param name="target">The new project-relative path.</param>
    /// <param name="authorized">Checks the current edit permission.</param>
    /// <param name="token">Stops before the move commits.</param>
    /// <returns>The operation.</returns>
    /// <exception cref="IOException">The source, target, permission or filesystem state is unsafe.</exception>
    internal static async Task MoveAsync(string root, string source, string target, Func<bool> authorized, CancellationToken token)
    {
        await _saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            RequireEdit(authorized, token);
            var sourcePath = ExplorerPath(root, source, directory: null, mustExist: true);
            var isDirectory = (File.GetAttributes(sourcePath) & FileAttributes.Directory) != 0;
            if (!isDirectory && IsBinaryPreview(source) != IsBinaryPreview(target))
            {
                throw new IOException("Keep the same file type when moving a binary preview or text document.");
            }

            var targetPath = ExplorerPath(root, target, isDirectory, mustExist: false);
            CheckMove(sourcePath, targetPath, isDirectory, token);
            RequireEdit(authorized, token);
            _ = ExplorerPath(root, source, isDirectory, mustExist: true);
            _ = ExplorerPath(root, target, isDirectory, mustExist: false);
            CheckMove(sourcePath, targetPath, isDirectory, token);
            RequireEdit(authorized, token);
            if (isDirectory)
            {
                Directory.Move(sourcePath, targetPath);
            }
            else
            {
                File.Move(sourcePath, targetPath);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new IOException("The workspace entry could not be moved safely.", exception);
        }
        finally
        {
            _ = _saving.Release();
        }
    }

    /// <summary>Enumerates a single checked directory with a bounded result count.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="relative">The relative directory.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <returns>The visible entries.</returns>
    /// <exception cref="IOException">The listing exceeds the supported size.</exception>
    private static string[] ListFolder(string root, string relative, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var fullRoot = CheckRoot(root);
        var path = relative is { Length: 0 } ? fullRoot : ExplorerPath(fullRoot, relative, directory: true, mustExist: true);
        var result = new List<string>();
        var examined = 0;
        CheckAncestors(path);
        foreach (var entry in Directory.EnumerateFileSystemEntries(path))
        {
            token.ThrowIfCancellationRequested();
            examined++;
            if (examined > MaximumEntries)
            {
                throw new IOException("Too many directory entries to show a complete listing. Choose a smaller project.");
            }

            var attributes = File.GetAttributes(entry);
            var directory = (attributes & FileAttributes.Directory) != 0;
            var name = Path.GetFileName(entry);
            if (!AllowedComponent(name, directory, attributes))
            {
                continue;
            }

            var child = Path.GetRelativePath(fullRoot, entry).Replace(Path.DirectorySeparatorChar, '/');
            if (child.Length <= MaximumPathLength)
            {
                result.Add(directory ? $"{child}/" : child);
            }
        }

        return Sorted(result);
    }

    /// <summary>Resolves checked existing parents and a checked final component.</summary>
    /// <param name="root">The project root.</param>
    /// <param name="relative">The portable relative path.</param>
    /// <param name="directory">The required entry type, or null when inferred.</param>
    /// <param name="mustExist">Whether the final component must exist.</param>
    /// <returns>The validated path.</returns>
    /// <exception cref="IOException">A component is unsafe or does not match the operation.</exception>
    private static string ExplorerPath(string root, string relative, bool? directory, bool mustExist)
    {
        var fullRoot = CheckRoot(root);
        CheckExplorerRelative(relative);
        var name = OperatingSystem.IsWindows() ? relative.Replace('\\', '/') : relative;
        var parts = name.Split('/');
        var current = fullRoot;
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            ValidatePart(part);
            current = Path.Combine(current, part);
            var last = index == parts.Length - 1;
            if (last && !mustExist)
            {
                CheckNewExplorerEntry(current, part, directory == true);
                continue;
            }

            CheckExistingExplorerEntry(current, part, last ? directory : true);
        }

        return current;
    }

    /// <summary>Rejects paths which can escape or cannot be resolved as portable relative paths.</summary>
    /// <param name="relative">The requested path.</param>
    /// <exception cref="IOException">The path is invalid.</exception>
    private static void CheckExplorerRelative(string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Length > MaximumPathLength || Path.IsPathRooted(relative) || relative.Contains(':', StringComparison.Ordinal))
        {
            throw new IOException("Choose a relative workspace path without a trailing separator.");
        }
    }

    /// <summary>Validates a new entry without replacing a file, directory or dangling link.</summary>
    /// <param name="path">The proposed absolute path.</param>
    /// <param name="name">The entry name.</param>
    /// <param name="directory">Whether the entry is a directory.</param>
    /// <exception cref="IOException">The entry is unsupported or already exists.</exception>
    private static void CheckNewExplorerEntry(string path, string name, bool directory)
    {
        if (!AllowedComponent(name, directory, FileAttributes.Normal) || File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            throw new IOException("The new workspace entry is unsafe or already exists.");
        }
    }

    /// <summary>Validates one existing entry and its expected type.</summary>
    /// <param name="path">The absolute path.</param>
    /// <param name="name">The entry name.</param>
    /// <param name="expected">The expected type, or null for either.</param>
    /// <exception cref="IOException">The entry is linked, hidden, unsupported or the wrong type.</exception>
    private static void CheckExistingExplorerEntry(string path, string name, bool? expected)
    {
        var attributes = File.GetAttributes(path);
        var directory = (attributes & FileAttributes.Directory) != 0;
        if (!AllowedComponent(name, directory, attributes) || (expected is { } required && directory != required))
        {
            throw new IOException("The workspace path is linked, hidden or unsupported.");
        }
    }

    /// <summary>Checks permission and cancellation immediately before changes.</summary>
    /// <param name="authorized">The live permission callback.</param>
    /// <param name="token">Stops the operation.</param>
    /// <exception cref="IOException">Editing is no longer authorized.</exception>
    private static void RequireEdit(Func<bool> authorized, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (authorized is null || !authorized())
        {
            throw new IOException("The project is no longer authorized for editing.");
        }
    }

    /// <summary>Rejects linked and read-only paths.</summary>
    /// <param name="path">An existing entry.</param>
    /// <exception cref="IOException">The path is linked or read-only.</exception>
    private static void CheckWritable(string path)
    {
        CheckAncestors(path);
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
        {
            throw new IOException("Read-only workspace entries cannot be changed.");
        }
    }

    /// <summary>Checks both parents and every child affected by a directory move.</summary>
    /// <param name="source">The source.</param>
    /// <param name="target">The destination.</param>
    /// <param name="directory">Whether the source is a directory.</param>
    /// <param name="token">Stops the check.</param>
    /// <exception cref="IOException">The move affects an unsafe or read-only entry.</exception>
    private static void CheckMove(string source, string target, bool directory, CancellationToken token)
    {
        CheckWritable(Path.GetDirectoryName(source)!);
        CheckWritable(Path.GetDirectoryName(target)!);
        CheckWritable(source);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (directory && target.StartsWith($"{source}{Path.DirectorySeparatorChar}", comparison))
        {
            throw new IOException("A directory cannot be moved into itself.");
        }

        if (directory)
        {
            CheckMoveContents(source, token);
        }
    }

    /// <summary>Checks the descendants affected by a directory move.</summary>
    /// <param name="source">The directory to move.</param>
    /// <param name="token">Stops the check.</param>
    /// <exception cref="IOException">A descendant is private, linked, read-only or beyond the limit.</exception>
    private static void CheckMoveContents(string source, CancellationToken token)
    {
        var pending = new Stack<string>();
        pending.Push(source);
        var examined = 0;
        while (pending.TryPop(out var current))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                token.ThrowIfCancellationRequested();
                examined++;
                if (examined > MaximumEntries || IsSecretName(Path.GetFileName(entry)) || IsSecretDirectory(Path.GetFileName(entry)))
                {
                    throw new IOException("The directory contains private or too many entries to move safely.");
                }

                CheckWritable(entry);
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                {
                    pending.Push(entry);
                }
            }
        }
    }

    /// <summary>Creates a temporary sibling and moves it into place without merging an existing directory.</summary>
    /// <param name="root">The selected project root.</param>
    /// <param name="relative">The intended relative directory.</param>
    /// <param name="path">The intended new directory.</param>
    /// <param name="authorized">Checks the current edit permission.</param>
    /// <param name="token">Stops before the move commits.</param>
    private static void CreateDirectory(string root, string relative, string path, Func<bool> authorized, CancellationToken token)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".agentgrid-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(temporary);
        try
        {
            _ = ExplorerPath(root, relative, directory: true, mustExist: false);
            CheckWritable(Path.GetDirectoryName(path)!);
            RequireEdit(authorized, token);
            Directory.Move(temporary, path);
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary);
            }
        }
    }
}
