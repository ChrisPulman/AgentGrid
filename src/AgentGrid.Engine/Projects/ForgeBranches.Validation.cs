// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Checks literal branch names and exact remote destinations.</summary>
internal static partial class ForgeBranches
{
    /// <summary>Refuses hidden index entries and any local changes before switching or publishing.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The completed validation.</returns>
    /// <exception cref="InvalidOperationException">Local changes or hidden index entries exist.</exception>
    private static async Task RequireCleanAsync(string root, CancellationToken token)
    {
        const string problem = "Commit or move tracked and untracked changes before this operation.";
        var directory = await ReadAsync(root, [Revision, "--absolute-git-dir"], token).ConfigureAwait(false);
        foreach (var state in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply", "sequencer" })
        {
            if (Path.Exists(Path.Combine(directory, state)))
            {
                throw new InvalidOperationException("Finish the merge, rebase or sequenced operation before publishing or switching.");
            }
        }

        var flags = await ReadAsync(root, ["ls-files", "-v", "-z"], token).ConfigureAwait(false);
        foreach (var entry in flags.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (entry[0] != 'H')
            {
                throw new InvalidOperationException(problem);
            }
        }

        var status = await ReadAsync(root, ["status", "--porcelain", "--untracked-files=all", "--ignore-submodules=none"], token).ConfigureAwait(false);
        if (status.Length != 0)
        {
            throw new InvalidOperationException(problem);
        }
    }

    /// <summary>Checks the unmodified origin without custom push routing.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="target">The exact destination displayed to the user.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The completed validation.</returns>
    /// <exception cref="InvalidOperationException">Routing differs or is ambiguous.</exception>
    private static async Task RequireDestinationAsync(string root, ForgeTarget target, CancellationToken token)
    {
        const string pattern = "^(url\\..*\\.(insteadof|pushinsteadof)|remote\\.origin\\.(mirror|push|receivepack)|push\\.pushoption|remote\\.pushdefault|branch\\..*\\.pushremote)$";
        _ = await GroupBranches.ReadAsync(root, token).ConfigureAwait(false);
        var routing = await Git.RunAsync(root, [Config, "--get-regexp", pattern], token).ConfigureAwait(false);
        var fetch = await ReadAsync(root, ["remote", "get-url", "--all", Origin], token).ConfigureAwait(false);
        var push = await ReadAsync(root, ["remote", "get-url", "--push", "--all", Origin], token).ConfigureAwait(false);
        if (routing.Code != 1 || fetch != target.Url || push != target.Url || target.Url.Length == 0 || target.Url.StartsWith('-'))
        {
            throw new InvalidOperationException("Origin changed or uses custom routing. Reopen review with one identical fetch and push destination.");
        }
    }

    /// <summary>Checks a literal branch without revision or option syntax.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="branch">A short branch name.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The validation.</returns>
    /// <exception cref="InvalidOperationException">The branch is ambiguous.</exception>
    private static async Task RequireBranchAsync(string root, string branch, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-') || branch == "HEAD" || branch.StartsWith("refs/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Choose a literal branch name without a refs prefix.");
        }

        _ = await ReadAsync(root, ["check-ref-format", $"{Heads}{branch}"], token).ConfigureAwait(false);
    }

    /// <summary>Reads the remote default branch from its symbolic advertisement.</summary>
    /// <param name="live">The advertisement.</param>
    /// <returns>The short branch.</returns>
    /// <exception cref="InvalidOperationException">The default is unknown.</exception>
    private static string DefaultBranch(string live)
    {
        const string prefix = "ref: refs/heads/";
        foreach (var line in live.Split('\n'))
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal) && line.EndsWith("\tHEAD", StringComparison.Ordinal))
            {
                return line[prefix.Length..line.IndexOf('\t')];
            }
        }

        throw new InvalidOperationException("The remote default branch is unknown. Enter its name explicitly.");
    }

    /// <summary>Reads one exact branch from the selected remote.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="target">The destination.</param>
    /// <param name="branch">The short branch.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The full commit identity.</returns>
    /// <exception cref="InvalidOperationException">The remote branch is missing or ambiguous.</exception>
    private static async Task<string> RemoteAsync(string root, ForgeTarget target, string branch, CancellationToken token)
    {
        const int fieldCount = 2;
        const int sha1Length = 40;
        const int sha256Length = 64;
        var live = await ReadAsync(root, ["ls-remote", "--heads", "--", target.Url, $"{Heads}{branch}"], token).ConfigureAwait(false);
        var fields = live.Split('\t');
        if (fields.Length != fieldCount || fields[1] != $"{Heads}{branch}" || fields[0].Length is not (sha1Length or sha256Length))
        {
            throw new InvalidOperationException("The selected remote branch is missing or ambiguous. Fetch and refresh.");
        }

        return fields[0];
    }

    /// <summary>Runs a literal Git command and bounds review output.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The output without final line breaks.</returns>
    /// <exception cref="InvalidOperationException">Git failed or output was too large.</exception>
    private static async Task<string> ReadAsync(string root, string[] arguments, CancellationToken token)
    {
        const int maximum = 100_000;
        var result = await Git.RunAsync(root, arguments, token).ConfigureAwait(false);
        if (!result.IsSuccess || result.Output.Length > maximum)
        {
            throw new InvalidOperationException("The branch operation failed. Check local changes, branch permissions and remote state, then refresh.");
        }

        return result.Output.TrimEnd('\r', '\n');
    }
}
