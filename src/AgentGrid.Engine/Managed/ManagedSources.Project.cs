// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Managed;

/// <summary>Locates project settings within a repository boundary.</summary>
internal sealed partial class ManagedSources
{
    /// <summary>Finds the nearest project settings without escaping a Git repository.</summary>
    /// <param name="folder">The fully qualified working directory.</param>
    /// <returns>The settings path, if a safe scope is available.</returns>
    private static string? ProjectPath(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        try
        {
            var start = ProjectStart(folder);
            if (start is null)
            {
                return null;
            }

            var boundary = GitBoundary(start);
            return FindProjectSettings(start, boundary);
        }
        catch (Exception error) when (IsReadFailure(error))
        {
            throw Failure(ProjectSource);
        }
    }

    /// <summary>Validates the supplied local working directory before filesystem lookup.</summary>
    /// <param name="folder">The fully qualified working directory.</param>
    /// <returns>The existing local directory or null for a synthetic scope.</returns>
    private static DirectoryInfo? ProjectStart(string folder)
    {
        if (folder.StartsWith("\\\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal))
        {
            throw Failure(ProjectSource);
        }

        var start = new DirectoryInfo(Path.GetFullPath(folder));
        CheckLinks(start.FullName, start.FullName);
        var attributes = Attributes(start.FullName);
        if (attributes is null || start.Parent is null)
        {
            return null;
        }

        if ((attributes.Value & FileAttributes.Directory) == 0)
        {
            throw Failure(ProjectSource);
        }

        return start;
    }

    /// <summary>Finds the nearest Git directory or worktree marker.</summary>
    /// <param name="start">The starting directory.</param>
    /// <returns>The Git boundary, or the original directory for unversioned folders.</returns>
    private static string GitBoundary(DirectoryInfo start)
    {
        for (var current = start; current is not null; current = current.Parent)
        {
            var marker = Path.Combine(current.FullName, ".git");
            if (Attributes(marker) is null)
            {
                continue;
            }

            CheckLinks(marker, marker);
            return current.FullName;
        }

        return start.FullName;
    }

    /// <summary>Finds the nearest existing settings file inside the boundary.</summary>
    /// <param name="start">The starting directory.</param>
    /// <param name="boundary">The inclusive traversal boundary.</param>
    /// <returns>The settings path or null.</returns>
    private static string? FindProjectSettings(DirectoryInfo start, string boundary)
    {
        for (var current = start; current is not null; current = current.Parent)
        {
            var settings = Path.Combine(current.FullName, ".agentgrid", "settings.json");
            CheckLinks(settings, Path.GetDirectoryName(settings)!);
            if (Attributes(settings) is not null)
            {
                return settings;
            }

            if (string.Equals(current.FullName, boundary, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return null;
    }
}
