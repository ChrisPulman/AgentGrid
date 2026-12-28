// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Creates and adopts task worktrees while retaining branches and refusing unsafe cleanup.</summary>
internal static class TaskWorktrees
{
    /// <summary>The full namespace of a local branch.</summary>
    private const string Heads = "refs/heads/";

    /// <summary>The worktree operation command.</summary>
    private const string Worktree = "worktree";

    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>Requests absolute metadata paths without cwd-dependent interpretation.</summary>
    private const string AbsolutePaths = "--path-format=absolute";

    /// <summary>The linked checkout's Git indirection file.</summary>
    private const string GitFile = ".git";

    /// <summary>Creates an independent branch from the explicitly chosen committed base.</summary>
    /// <param name="root">The source checkout root.</param>
    /// <param name="target">The new absolute folder, outside the source checkout.</param>
    /// <param name="branch">A new local branch, or empty to generate a task branch.</param>
    /// <param name="baseRef">The explicitly chosen branch, tag or commit.</param>
    /// <param name="refresh">Whether to fetch origin before resolving the base.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The actual newly created branch.</returns>
    /// <exception cref="InvalidOperationException">The paths, branch or base are unsafe.</exception>
    internal static async Task<string> CreateAsync(string root, string target, string branch, string baseRef, bool refresh, CancellationToken token)
    {
        var paths = await PathsAsync(root, target, token).ConfigureAwait(false);
        RequireNew(paths.Target);
        var actual = string.IsNullOrEmpty(branch) ? $"agentgrid/task-{Guid.NewGuid():N}" : branch;
        await RequireBranchAsync(paths.Root, actual, token).ConfigureAwait(false);
        RequireRef(baseRef);
        if (refresh)
        {
            _ = await ReadAsync(paths.Root, ["fetch", "--no-recurse-submodules", "--", "origin"], token).ConfigureAwait(false);
        }

        var commit = await ReadAsync(paths.Root, [Revision, "--verify", "--end-of-options", $"{baseRef}^{{commit}}"], token).ConfigureAwait(false);
        if (!Repository.IsCommit(commit))
        {
            throw new InvalidOperationException("The selected base did not resolve to a commit.");
        }

        _ = await ReadAsync(paths.Root, [Worktree, "add", "-b", actual, "--", paths.Target, commit], token).ConfigureAwait(false);
        return actual;
    }

    /// <summary>Adopts only a registered linked checkout in the source repository.</summary>
    /// <param name="root">The source checkout root.</param>
    /// <param name="target">The existing linked checkout root.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The existing local branch, without modifying files.</returns>
    /// <exception cref="InvalidOperationException">The worktree identity is unsafe.</exception>
    internal static async Task<string> ImportAsync(string root, string target, CancellationToken token)
    {
        var paths = await PathsAsync(root, target, token).ConfigureAwait(false);
        return await IdentityAsync(paths.Root, paths.Target, string.Empty, token).ConfigureAwait(false);
    }

    /// <summary>Checks the exact retained identity and reports anything that prevents removal.</summary>
    /// <param name="root">The source checkout root.</param>
    /// <param name="target">The retained worktree root.</param>
    /// <param name="branch">The exact expected local branch.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>Empty for a removable worktree, otherwise a preservation reason.</returns>
    /// <exception cref="InvalidOperationException">The worktree identity changed.</exception>
    internal static async Task<string> InspectAsync(string root, string target, string branch, CancellationToken token)
    {
        var paths = await PathsAsync(root, target, token).ConfigureAwait(false);
        await RequireBranchAsync(paths.Root, branch, token).ConfigureAwait(false);
        _ = await IdentityAsync(paths.Root, paths.Target, branch, token).ConfigureAwait(false);
        return await ChangesAsync(paths.Target, token).ConfigureAwait(false);
    }

    /// <summary>Removes only a strictly clean linked checkout without deleting its branch.</summary>
    /// <param name="root">The source checkout root.</param>
    /// <param name="target">The retained checkout root.</param>
    /// <param name="branch">The exact expected local branch.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The no-force cleanup operation.</returns>
    /// <exception cref="InvalidOperationException">Identity or cleanliness cannot be established.</exception>
    internal static async Task RemoveAsync(string root, string target, string branch, CancellationToken token)
    {
        var paths = await PathsAsync(root, target, token).ConfigureAwait(false);
        var problem = await InspectAsync(paths.Root, paths.Target, branch, token).ConfigureAwait(false);
        if (problem.Length != 0)
        {
            throw new InvalidOperationException(problem);
        }

        _ = await IdentityAsync(paths.Root, paths.Target, branch, token).ConfigureAwait(false);
        _ = await ReadAsync(paths.Root, [Worktree, "remove", "--", paths.Target], token).ConfigureAwait(false);
    }

    /// <summary>Reopens a retained local branch in an absent target without resetting it.</summary>
    /// <param name="root">The source checkout root.</param>
    /// <param name="target">The now-absent retained checkout folder.</param>
    /// <param name="branch">The retained local branch.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The no-force worktree creation.</returns>
    /// <exception cref="InvalidOperationException">The target is occupied or branch is unavailable.</exception>
    internal static async Task ReopenAsync(string root, string target, string branch, CancellationToken token)
    {
        var paths = await PathsAsync(root, target, token).ConfigureAwait(false);
        RequireNew(paths.Target);
        await RequireBranchAsync(paths.Root, branch, token).ConfigureAwait(false);
        _ = await ReadAsync(paths.Root, ["show-ref", "--verify", "--", $"{Heads}{branch}"], token).ConfigureAwait(false);
        _ = await ReadAsync(paths.Root, [Worktree, "add", "--", paths.Target, branch], token).ConfigureAwait(false);
    }

    /// <summary>Rejects revision arguments that could be interpreted as options or contain controls.</summary>
    /// <param name="value">The explicitly selected revision.</param>
    /// <exception cref="InvalidOperationException">The ref is blank, option-like or contains control characters.</exception>
    private static void RequireRef(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value[0] == '-')
        {
            throw new InvalidOperationException("Choose an explicit Git revision or safe local branch name.");
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                throw new InvalidOperationException("Git revisions and branches must not contain control characters.");
            }
        }
    }

    /// <summary>Validates a canonical local ref without expanding checkout shorthand.</summary>
    /// <param name="root">The source root.</param>
    /// <param name="branch">The local branch name.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The validation operation.</returns>
    /// <exception cref="InvalidOperationException">The branch name is unsafe.</exception>
    private static async Task RequireBranchAsync(string root, string branch, CancellationToken token)
    {
        RequireRef(branch);
        if (branch == "HEAD" || branch.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a local branch name without a refs prefix.");
        }

        _ = await ReadAsync(root, ["check-ref-format", $"{Heads}{branch}"], token).ConfigureAwait(false);
    }

    /// <summary>Requires an absent path rather than taking ownership of any existing folder.</summary>
    /// <param name="target">The checked absolute target.</param>
    /// <exception cref="InvalidOperationException">The target already exists.</exception>
    private static void RequireNew(string target)
    {
        if (Path.Exists(target))
        {
            throw new InvalidOperationException("The worktree target already exists. Choose a new folder.");
        }
    }

    /// <summary>Normalizes absolute paths and rejects user-controlled links in every ancestor.</summary>
    /// <param name="path">An absolute directory path, possibly not yet created.</param>
    /// <returns>The normalized safe path.</returns>
    /// <exception cref="InvalidOperationException">The path is relative, linked or contains a regular-file ancestor.</exception>
    private static string SafePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException("Choose absolute local worktree directories.");
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(path));
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0)
                {
                    throw new InvalidOperationException("Worktree directories must not contain links or regular-file ancestors.");
                }
            }
            catch (FileNotFoundException)
            {
                // New targets may have absent final directory components.
            }
            catch (DirectoryNotFoundException)
            {
                // Continue validating the existing ancestors of a new target.
            }
        }

        return full;
    }

    /// <summary>Compares filesystem paths with the platform's normal case sensitivity.</summary>
    /// <param name="first">The first normalized path.</param>
    /// <param name="second">The second normalized path.</param>
    /// <returns>Whether the paths name the same location.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SamePath(string first, string second) => string.Equals(first, second, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Checks whether one normalized directory contains another.</summary>
    /// <param name="parent">The possible parent.</param>
    /// <param name="child">The possible child.</param>
    /// <returns>Whether the child is the parent or lies beneath it.</returns>
    private static bool ContainsPath(string parent, string child)
    {
        var relative = Path.GetRelativePath(parent, child);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal);
    }

    /// <summary>Requires an exact source root and independent target before any mutation.</summary>
    /// <param name="root">The source directory.</param>
    /// <param name="target">The target directory.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The checked normalized paths.</returns>
    /// <exception cref="InvalidOperationException">The source is not a checkout root or paths overlap.</exception>
    private static async Task<(string Root, string Target)> PathsAsync(string root, string target, CancellationToken token)
    {
        var source = SafePath(root);
        var destination = SafePath(target);
        var actual = await Repository.FindRootAsync(source, token).ConfigureAwait(false);
        if (actual.Length == 0 || !SamePath(source, StoragePath.FullName(actual)) || ContainsPath(source, destination) || ContainsPath(destination, source))
        {
            throw new InvalidOperationException("Choose an exact Git checkout root and a separate target outside its directory tree.");
        }

        return (source, destination);
    }

    /// <summary>Matches a registered linked checkout, exact local branch and common repository.</summary>
    /// <param name="root">The checked source root.</param>
    /// <param name="target">The checked target root.</param>
    /// <param name="expected">The expected branch, or empty when importing.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The exact existing local branch.</returns>
    /// <exception cref="InvalidOperationException">The target is unrelated, detached, unregistered or switched.</exception>
    private static async Task<string> IdentityAsync(string root, string target, string expected, CancellationToken token)
    {
        var marker = Path.Combine(target, GitFile);
        if (!File.Exists(marker) || (File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("Only an existing linked worktree can be adopted or removed.");
        }

        var actualRoot = await Repository.FindRootAsync(target, token).ConfigureAwait(false);
        var sourceGit = SafePath(await ReadAsync(root, [Revision, AbsolutePaths, "--git-common-dir"], token).ConfigureAwait(false));
        var targetGit = SafePath(await ReadAsync(target, [Revision, AbsolutePaths, "--git-common-dir"], token).ConfigureAwait(false));
        var targetAdmin = SafePath(await ReadAsync(target, [Revision, AbsolutePaths, "--git-dir"], token).ConfigureAwait(false));
        if (SamePath(targetAdmin, targetGit))
        {
            throw new InvalidOperationException("The main worktree cannot be adopted or removed, including repositories using a separate Git directory.");
        }

        if (!SamePath(target, StoragePath.FullName(actualRoot)) || !SamePath(sourceGit, targetGit) || !await RegisteredAsync(root, target, token).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The target is not a registered linked checkout of this repository.");
        }

        var reference = await ReadAsync(target, ["symbolic-ref", "--quiet", "HEAD"], token).ConfigureAwait(false);
        if (!reference.StartsWith(Heads, StringComparison.Ordinal) || (expected.Length != 0 && reference != $"{Heads}{expected}"))
        {
            throw new InvalidOperationException("The worktree is detached or no longer uses the expected task branch.");
        }

        return reference[Heads.Length..];
    }

    /// <summary>Checks Git's NUL-delimited registration without interpreting quoted filenames.</summary>
    /// <param name="root">The source checkout.</param>
    /// <param name="target">The target checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>Whether the exact target is registered.</returns>
    private static async Task<bool> RegisteredAsync(string root, string target, CancellationToken token)
    {
        const string Prefix = "worktree ";
        var listing = await ReadAsync(root, [Worktree, "list", "--porcelain", "-z"], token).ConfigureAwait(false);
        foreach (var field in listing.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field.StartsWith(Prefix, StringComparison.Ordinal) && SamePath(StoragePath.FullName(field[Prefix.Length..]), target))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Rejects hidden index flags, all gitlinks and every kind of local file change.</summary>
    /// <param name="target">The identity-checked worktree.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>Empty when safe, otherwise a preservation reason.</returns>
    private static async Task<string> ChangesAsync(string target, CancellationToken token)
    {
        var flags = await ReadAsync(target, ["ls-files", "-v", "-z"], token).ConfigureAwait(false);
        foreach (var field in flags.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field[0] != 'H')
            {
                return "The worktree has skip-worktree, assume-unchanged or other exceptional index entries. Its files were kept.";
            }
        }

        var index = await ReadAsync(target, ["ls-files", "--stage", "-z"], token).ConfigureAwait(false);
        foreach (var field in index.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field.StartsWith("160000 ", StringComparison.Ordinal))
            {
                return "The worktree contains submodules. Inspect and relocate them before cleanup; no forced removal is allowed.";
            }
        }

        var changes = await ReadAsync(target, ["-c", "core.fsmonitor=false", "status", "--porcelain", "--untracked-files=all", "--ignored", "--ignore-submodules=none"], token).ConfigureAwait(false);
        return changes.Length == 0 ? string.Empty : "The worktree contains tracked, untracked or ignored changes. Commit or move them before cleanup; its files were kept.";
    }

    /// <summary>Runs Git with hooks and executable filesystem-monitor helpers disabled.</summary>
    /// <param name="folder">The checked repository directory.</param>
    /// <param name="arguments">The operation and separate literal arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The command's output.</returns>
    /// <exception cref="InvalidOperationException">A non-directory hook path cannot be established.</exception>
    private static Task<string> ReadAsync(string folder, string[] arguments, CancellationToken token)
    {
        var executable = Environment.ProcessPath;
        if (executable is null || !File.Exists(executable))
        {
            throw new InvalidOperationException("The running executable cannot be identified to disable Git hooks safely.");
        }

        var hooks = Path.Combine(executable, "agentgrid-disabled-hooks");
        return Git.ReadAsync(folder, ["-c", $"core.hooksPath={hooks}", "-c", "core.fsmonitor=false", .. arguments], token);
    }
}
