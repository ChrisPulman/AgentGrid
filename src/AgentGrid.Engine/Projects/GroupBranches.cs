// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Reads and aligns exact group checkout branches without discarding local content.</summary>
internal static class GroupBranches
{
    /// <summary>The namespace of local branches.</summary>
    private const string Heads = "refs/heads/";

    /// <summary>Reads the current local branch of an exact checkout root.</summary>
    /// <param name="root">The absolute group directory.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The local branch, or empty for a plain directory.</returns>
    /// <exception cref="InvalidOperationException">The directory or repository identity is unsafe.</exception>
    internal static async Task<string> ReadAsync(string root, CancellationToken token)
    {
        var folder = SafePath(root);
        var result = await RunAsync(folder, ["rev-parse", "--show-toplevel"], token).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            for (var current = folder; current is not null; current = Path.GetDirectoryName(current))
            {
                if (Path.Exists(Path.Combine(current, ".git")) || (File.Exists(Path.Combine(current, "HEAD")) && Directory.Exists(Path.Combine(current, "objects"))))
                {
                    throw new InvalidOperationException("The group directory contains an invalid or bare Git repository.");
                }
            }

            return string.Empty;
        }

        var actual = SafePath(result.Output.TrimEnd('\n'));
        if (!string.Equals(folder, actual, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose the exact Git checkout root, rather than a directory inside it.");
        }

        var reference = await ReadGitAsync(folder, ["symbolic-ref", "--quiet", "HEAD"], token).ConfigureAwait(false);
        if (!reference.StartsWith(Heads, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The group checkout must use a local branch.");
        }

        _ = await ReadGitAsync(folder, ["rev-parse", "--verify", "HEAD^{commit}"], token).ConfigureAwait(false);
        return reference[Heads.Length..];
    }

    /// <summary>Switches a clean checkout to an exact local branch, creating it at HEAD when absent.</summary>
    /// <param name="root">The absolute group checkout root.</param>
    /// <param name="branch">The literal local branch name.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The branch alignment operation.</returns>
    /// <exception cref="InvalidOperationException">The branch, identity or checkout contents are unsafe.</exception>
    internal static async Task AlignAsync(string root, string branch, CancellationToken token)
    {
        var current = await ReadAsync(root, token).ConfigureAwait(false);
        if (current.Length == 0)
        {
            throw new InvalidOperationException("Plain group directories cannot switch Git branches.");
        }

        if (string.IsNullOrWhiteSpace(branch) || branch[0] == '-' || branch == "HEAD" || branch.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a safe local branch name without a refs prefix.");
        }

        foreach (var character in branch)
        {
            if (char.IsControl(character))
            {
                throw new InvalidOperationException("Branch names must not contain control characters.");
            }
        }

        _ = await ReadGitAsync(root, ["check-ref-format", $"{Heads}{branch}"], token).ConfigureAwait(false);
        if (current == branch)
        {
            return;
        }

        await RequireCleanAsync(root, token).ConfigureAwait(false);

        var exists = await RunAsync(root, ["show-ref", "--verify", "--quiet", "--", $"{Heads}{branch}"], token).ConfigureAwait(false);
        _ = await ReadGitAsync(root, exists.IsSuccess ? ["switch", "--no-guess", "--", branch] : ["switch", "--no-guess", "-c", branch, "HEAD"], token).ConfigureAwait(false);
    }

    /// <summary>Refuses hidden index entries, submodules and all local content changes.</summary>
    /// <param name="root">The checked checkout root.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The cleanliness check.</returns>
    /// <exception cref="InvalidOperationException">Local contents cannot be safely switched.</exception>
    private static async Task RequireCleanAsync(string root, CancellationToken token)
    {
        const string Problem = "Commit or move all tracked, untracked and ignored changes before switching group branches.";
        var flags = await ReadGitAsync(root, ["ls-files", "-v", "-z"], token).ConfigureAwait(false);
        foreach (var field in flags.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field[0] != 'H')
            {
                throw new InvalidOperationException(Problem);
            }
        }

        var entries = await ReadGitAsync(root, ["ls-files", "--stage", "-z"], token).ConfigureAwait(false);
        foreach (var field in entries.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field.StartsWith("160000 ", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(Problem);
            }
        }

        var changes = await ReadGitAsync(root, ["status", "--porcelain", "--untracked-files=all", "--ignored", "--ignore-submodules=none"], token).ConfigureAwait(false);
        if (changes.Length != 0)
        {
            throw new InvalidOperationException(Problem);
        }
    }

    /// <summary>Requires an existing absolute directory with no redirected ancestors.</summary>
    /// <param name="path">The selected directory.</param>
    /// <returns>The normalized path.</returns>
    /// <exception cref="InvalidOperationException">The path is missing, relative or redirected.</exception>
    private static string SafePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
        {
            throw new InvalidOperationException("Choose an existing absolute group directory.");
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(path));
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Group directories must not contain linked ancestors.");
            }
        }

        var marker = Path.Combine(full, ".git");
        if (Path.Exists(marker) && (File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("The Git directory must not be a filesystem link.");
        }

        return full;
    }

    /// <summary>Reads a Git command that must succeed.</summary>
    /// <param name="root">The checked root.</param>
    /// <param name="arguments">The literal arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The output without its final newline.</returns>
    private static async Task<string> ReadGitAsync(string root, string[] arguments, CancellationToken token) =>
        (await RunAsync(root, arguments, token).ConfigureAwait(false)).Require().TrimEnd('\n');

    /// <summary>Runs Git with checkout hooks and filesystem monitor helpers disabled.</summary>
    /// <param name="root">The checked root.</param>
    /// <param name="arguments">The literal arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The command result.</returns>
    /// <exception cref="InvalidOperationException">A safe disabled hook location cannot be identified.</exception>
    private static Task<GitResult> RunAsync(string root, string[] arguments, CancellationToken token)
    {
        var executable = Environment.ProcessPath;
        if (executable is null || !File.Exists(executable))
        {
            throw new InvalidOperationException("The running executable cannot be identified to disable Git hooks safely.");
        }

        return Git.RunAsync(root, ["-c", $"core.hooksPath={Path.Combine(executable, "agentgrid-disabled-hooks")}", "-c", "core.fsmonitor=false", .. arguments], token);
    }
}
