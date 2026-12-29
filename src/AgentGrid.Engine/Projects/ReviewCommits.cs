// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Commits a reviewed index entry without changing the user's index or files.</summary>
internal static class ReviewCommits
{
    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The problem with an ambiguous selected path.</summary>
    private const string UnsafePath = "Select one safe relative file path.";

    /// <summary>Returns fully qualified repository paths.</summary>
    private const string AbsolutePaths = "--path-format=absolute";

    /// <summary>Resolves a repository metadata path.</summary>
    private const string GitPath = "--git-path";

    /// <summary>The staging area filename.</summary>
    private const string IndexName = "index";

    /// <summary>Captures the selected staged patch and repository identity.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="path">One relative literal path.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The complete staged review.</returns>
    /// <exception cref="InvalidOperationException">The selected change is unsafe.</exception>
    internal static async Task<ReviewCommit> PreviewAsync(string root, string path, CancellationToken token)
    {
        RequirePath(path);
        RequirePhysicalPath(root, path);

        var branch = await Git.ReadAsync(root, ["symbolic-ref", "--quiet", "HEAD"], token).ConfigureAwait(false);
        if (!branch.StartsWith("refs/heads/", StringComparison.Ordinal)
            || !(await Git.RunAsync(root, ["check-ref-format", branch], token).ConfigureAwait(false)).IsSuccess)
        {
            throw new InvalidOperationException("Check out a valid local branch before committing.");
        }

        var gitDirectory = await Git.ReadAsync(root, [Revision, "--absolute-git-dir"], token).ConfigureAwait(false);
        foreach (var state in new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply", "sequencer" })
        {
            if (Path.Exists(Path.Combine(gitDirectory, state)))
            {
                throw new InvalidOperationException("Finish the merge, rebase or sequenced operation before committing.");
            }
        }

        if ((await Git.ReadAsync(root, ["ls-files", "--unmerged"], token).ConfigureAwait(false)).Length != 0)
        {
            throw new InvalidOperationException("Resolve the conflicted index before committing.");
        }

        var head = await Git.ReadAsync(root, [Revision, "--verify", "HEAD"], token).ConfigureAwait(false);
        var entry = await Git.ReadAsync(root, ["--literal-pathspecs", "ls-files", "--stage", "-z", "--", path], token).ConfigureAwait(false);
        var patch = await Git.ReadAsync(
            root,
            ["--literal-pathspecs", "diff", "--cached", "--binary", "--full-index", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--", path],
            token).ConfigureAwait(false);
        RequireEntry(entry, patch);

        var index = await Git.ReadAsync(root, [Revision, AbsolutePaths, GitPath, IndexName], token).ConfigureAwait(false);
        var identity = $"{await FingerprintAsync(index, token).ConfigureAwait(false)}\n"
            + $"{await FingerprintAsync(Path.Combine(root, path), token).ConfigureAwait(false)}\n{gitDirectory}";
        return new(path, patch, branch, head, identity) { Entry = entry };
    }

    /// <summary>Creates a private detached commit and atomically advances the reviewed branch.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="preview">The exact review to revalidate.</param>
    /// <param name="message">The commit message.</param>
    /// <param name="token">Stops Git before publication.</param>
    /// <returns>The new commit identifier.</returns>
    /// <exception cref="InvalidOperationException">The review changed or is unsafe.</exception>
    /// <exception cref="ArgumentNullException">The review is missing.</exception>
    internal static async Task<string> CommitAsync(string root, ReviewCommit preview, string message, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (string.IsNullOrWhiteSpace(message) || message.Contains('\0', StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Enter a commit message.");
        }

        var account = await GitAccount.ResolveAsync(root, token).ConfigureAwait(false);
        GitAttribution.ValidateCommit(message, account);
        await RequireCurrentAsync(root, preview, token).ConfigureAwait(false);
        var temporary = Directory.CreateTempSubdirectory("agentgrid-review-").FullName;
        try
        {
            var common = await Git.ReadAsync(root, [Revision, AbsolutePaths, "--git-common-dir"], token).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(temporary, "commondir"), $"{common}\n", token).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(temporary, "HEAD"), $"{preview.Head}\n", token).ConfigureAwait(false);
            var configuration = await Git.ReadAsync(root, [Revision, AbsolutePaths, GitPath, "config.worktree"], token).ConfigureAwait(false);
            if (File.Exists(configuration))
            {
                File.Copy(configuration, Path.Combine(temporary, "config.worktree"));
            }

            _ = await RunPrivateAsync(root, temporary, ["read-tree", preview.Head], token).ConfigureAwait(false);
            if (preview.Entry.Length == 0)
            {
                _ = await RunPrivateAsync(root, temporary, ["update-index", "--force-remove", "--", preview.Path], token).ConfigureAwait(false);
            }
            else
            {
                var fields = preview.Entry[..preview.Entry.IndexOf('\t')].Split(' ');
                _ = await RunPrivateAsync(root, temporary, ["update-index", "--add", "--cacheinfo", fields[0], fields[1], preview.Path], token).ConfigureAwait(false);
            }

            var tree = await RunPrivateAsync(root, temporary, ["write-tree"], token).ConfigureAwait(false);
            _ = await RunPrivateAsync(root, temporary, ["commit", "--no-status", "-m", message], token).ConfigureAwait(false);
            var commit = await RunPrivateAsync(root, temporary, [Revision, "HEAD"], token).ConfigureAwait(false);
            if (await RunPrivateAsync(root, temporary, [Revision, "HEAD^{tree}"], token).ConfigureAwait(false) != tree
                || await RunPrivateAsync(root, temporary, [Revision, "HEAD^"], token).ConfigureAwait(false) != preview.Head)
            {
                throw new InvalidOperationException("A commit hook changed the reviewed contents. The branch was kept.");
            }

            var actualMessage = await RunPrivateAsync(root, temporary, ["log", "-1", "--format=%B", commit, "--"], token).ConfigureAwait(false);
            GitAttribution.ValidateCommit(actualMessage, account);

            var originalIndex = await Git.ReadAsync(root, [Revision, AbsolutePaths, GitPath, IndexName], token).ConfigureAwait(false);
            var originalHead = await Git.ReadAsync(root, [Revision, AbsolutePaths, GitPath, "HEAD"], token).ConfigureAwait(false);
            await using var indexLock = new FileStream($"{originalIndex}.lock", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            await using var headLock = new FileStream($"{originalHead}.lock", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            await RequireCurrentAsync(root, preview, token).ConfigureAwait(false);

            // Publish from the detached Git directory so Git locks the shared branch
            // without trying to acquire the checkout's HEAD lock a second time.
            _ = await RunPrivateAsync(root, temporary, ["update-ref", "-m", "AgentGrid reviewed commit", preview.Branch, commit, preview.Head], token).ConfigureAwait(false);
            return commit;
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }

    /// <summary>Requires one ordinary staged entry and its complete patch.</summary>
    /// <param name="entry">The stage entries.</param>
    /// <param name="patch">The reviewed patch.</param>
    /// <exception cref="InvalidOperationException">The entry cannot be committed safely.</exception>
    private static void RequireEntry(string entry, string patch)
    {
        if (patch.Length == 0 || patch.Length > 400_000 || entry.IndexOf('\0') != entry.LastIndexOf('\0')
            || (entry.Length > 0 && !entry.Contains(" 0\t", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Select one staged file with a complete reviewable diff.");
        }

        if (entry.Length > 0 && !entry.StartsWith("100644 ", StringComparison.Ordinal) && !entry.StartsWith("100755 ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Review commits support regular files only.");
        }
    }

    /// <summary>Rejects ambiguous path syntax and metadata paths.</summary>
    /// <param name="path">The selected path.</param>
    /// <exception cref="InvalidOperationException">The path is unsafe.</exception>
    private static void RequirePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(UnsafePath);
        }

        foreach (var part in path.Split('/'))
        {
            if (part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(UnsafePath);
            }
        }

        RequireCharacters(path);
    }

    /// <summary>Rejects control characters and alternate stream syntax.</summary>
    /// <param name="path">The selected path.</param>
    /// <exception cref="InvalidOperationException">The path is ambiguous.</exception>
    private static void RequireCharacters(string path)
    {
        foreach (var character in path)
        {
            if (char.IsControl(character) || character == ':')
            {
                throw new InvalidOperationException(UnsafePath);
            }
        }
    }

    /// <summary>Refuses symbolic links and junctions along the selected path.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The selected relative path.</param>
    /// <exception cref="InvalidOperationException">A component redirects access.</exception>
    private static void RequirePhysicalPath(string root, string path)
    {
        var current = Path.GetFullPath(root);
        foreach (var part in path.Split('/'))
        {
            current = Path.Combine(current, part);
            if (Path.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Select a regular file without linked parent folders.");
            }
        }
    }

    /// <summary>Hashes raw content without retaining the file in memory.</summary>
    /// <param name="path">The file to fingerprint.</param>
    /// <param name="token">Stops the read.</param>
    /// <returns>The content hash or absence marker.</returns>
    private static async Task<string> FingerprintAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path))
        {
            return "absent";
        }

        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false));
    }

    /// <summary>Refuses a stale review before publishing.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="preview">The captured review.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The verification.</returns>
    /// <exception cref="InvalidOperationException">The review is stale.</exception>
    private static async Task RequireCurrentAsync(string root, ReviewCommit preview, CancellationToken token)
    {
        if (await PreviewAsync(root, preview.Path, token).ConfigureAwait(false) != preview)
        {
            throw new InvalidOperationException("The branch, index or working changes changed. Review the staged file again.");
        }
    }

    /// <summary>Uses an isolated HEAD and index with the user's configured identity and hooks.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="directory">The private Git directory.</param>
    /// <param name="arguments">The Git arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The command output.</returns>
    private static async Task<string> RunPrivateAsync(string root, string directory, string[] arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var name in new[] { "GIT_COMMON_DIR", "GIT_INDEX_FILE" })
        {
            _ = start.Environment.Remove(name);
        }

        start.Environment["GIT_DIR"] = directory;
        start.Environment["GIT_WORK_TREE"] = root;
        start.Environment["GIT_INDEX_FILE"] = Path.Combine(directory, IndexName);
        GitInteraction.Configure(start);
        start.Environment["GIT_EDITOR"] = "true";
        if (arguments[0] == "commit")
        {
            await GitPublication.ConfigureAsync(start, root, token).ConfigureAwait(false);
        }

        return (await ToolProcess.RunAsync(start, token).ConfigureAwait(false)).Require().TrimEnd('\n');
    }
}
