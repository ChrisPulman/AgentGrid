// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Creates experimental worktrees and refuses destructive cleanup.</summary>
internal static class BranchWorktrees
{
    /// <summary>The branch namespace reserved for experiments.</summary>
    internal const string Prefix = "agentgrid/branch-";

    /// <summary>Runs an explicitly requested worktree operation.</summary>
    /// <param name="folder">The source repository.</param>
    /// <param name="command">The target and branch.</param>
    /// <param name="cancellationToken">Stops Git.</param>
    /// <returns>The target folder or a cleanup result.</returns>
    /// <exception cref="InvalidOperationException">The request is unsafe.</exception>
    internal static async Task<ProjectAnswer> RunAsync(string folder, ProjectCommand command, CancellationToken cancellationToken)
    {
        var root = await Repository.FindRootAsync(folder, cancellationToken).ConfigureAwait(false);
        if (root.Length == 0 || !Path.IsPathFullyQualified(command.Target) || !command.Name.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(command.Name.AsSpan(Prefix.Length), "N", out _))
        {
            throw new InvalidOperationException("Choose an absolute target folder and a valid experimental branch.");
        }

        var target = Path.GetFullPath(command.Target);
        if (command.Action is ProjectAction.CreateWorktree or ProjectAction.CreateCandidate)
        {
            RequireNewTarget(root, target);
            var revision = command.Action == ProjectAction.CreateCandidate
                ? await CandidateReview.RequireBaseAsync(root, command.ComparisonBase, cancellationToken).ConfigureAwait(false)
                : "HEAD";
            _ = await Git.ReadAsync(root, ["worktree", "add", "-b", command.Name, "--", target, revision], cancellationToken).ConfigureAwait(false);
            return new() { Folder = target, Text = command.Name };
        }

        await RequireIdentityAsync(root, target, command.Name, cancellationToken).ConfigureAwait(false);
        if (command.Action != ProjectAction.RemoveWorktree)
        {
            return await CandidateReview.RunAsync(root, command with { Target = target }, cancellationToken).ConfigureAwait(false);
        }

        var changes = await Git.ReadAsync(target, ["status", "--porcelain", "--untracked-files=all", "--ignored"], cancellationToken).ConfigureAwait(false);
        if (changes.Length > 0)
        {
            throw new InvalidOperationException("The worktree contains changed, untracked or ignored files. Commit or move them before cleanup. Its files were kept.");
        }

        _ = await Git.ReadAsync(root, ["worktree", "remove", "--", target], cancellationToken).ConfigureAwait(false);
        return new() { Folder = target, Text = $"Worktree removed. Commits remain on {command.Name}." };
    }

    /// <summary>Matches Git's physical checkout path even beneath aliases such as /var on macOS.</summary>
    /// <param name="path">An absolute path whose last components may not exist yet.</param>
    /// <param name="depth">The number of redirected parent paths already resolved.</param>
    /// <returns>The resolved existing prefix followed by the requested new folders.</returns>
    /// <exception cref="InvalidOperationException">The path contains too many redirects.</exception>
    internal static string PhysicalPath(string path, int depth = 0)
    {
        const int MaxRedirects = 40;
        if (depth > MaxRedirects)
        {
            throw new InvalidOperationException("Too many links in the selected worktree path.");
        }

        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if (Directory.Exists(current) && Directory.ResolveLinkTarget(current, returnFinalTarget: true) is { } destination)
            {
                // The final component is resolved, but the destination can itself start under a linked parent.
                current = PhysicalPath(destination.FullName, depth + 1);
            }
        }

        return current;
    }

    /// <summary>Keeps experiments out of the source checkout and refuses existing files.</summary>
    /// <param name="root">The source checkout.</param>
    /// <param name="target">The new checkout.</param>
    /// <exception cref="InvalidOperationException">The folder is occupied or nested in the source.</exception>
    private static void RequireNewTarget(string root, string target)
    {
        if (Path.Exists(target))
        {
            throw new InvalidOperationException("The target already exists. Choose a new folder.");
        }

        var relative = Path.GetRelativePath(PhysicalPath(root), PhysicalPath(target));
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a target outside the source checkout so its files stay independent.");
        }
    }

    /// <summary>Checks the worktree identity before comparing or removing it.</summary>
    /// <param name="root">The source repository.</param>
    /// <param name="target">The experimental worktree.</param>
    /// <param name="branch">The branch it must still use.</param>
    /// <param name="cancellationToken">Stops Git.</param>
    /// <returns>The check.</returns>
    /// <exception cref="InvalidOperationException">The checkout is changed or unrelated.</exception>
    private static async Task RequireIdentityAsync(string root, string target, string branch, CancellationToken cancellationToken)
    {
        // A linked worktree has a .git file. Never remove the main checkout or another experiment.
        if (!File.Exists(Path.Combine(target, ".git"))
            || await Git.ReadAsync(target, ["symbolic-ref", "--short", "HEAD"], cancellationToken).ConfigureAwait(false) != branch)
        {
            throw new InvalidOperationException("The target is not the original experimental worktree. Its files were kept.");
        }

        var sourceGit = await Git.ReadAsync(root, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellationToken).ConfigureAwait(false);
        var targetGit = await Git.ReadAsync(target, ["rev-parse", "--path-format=absolute", "--git-common-dir"], cancellationToken).ConfigureAwait(false);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(sourceGit, targetGit, comparison))
        {
            throw new InvalidOperationException("The target belongs to another repository. Its files were kept.");
        }
    }
}
