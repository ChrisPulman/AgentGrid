// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Reviews one worktree without merging any of its siblings.</summary>
internal static class CandidateReview
{
    /// <summary>Largest complete review sent over the project channel.</summary>
    private const int MaxPreview = 400_000;

    /// <summary>Captures the source branch and commit before dispatch.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The clean source identity.</returns>
    /// <exception cref="InvalidOperationException">The source is unsuitable for a comparison.</exception>
    internal static async Task<ProjectAnswer> PrepareAsync(string folder, CancellationToken token)
    {
        var root = await Repository.FindRootAsync(folder, token).ConfigureAwait(false);
        if (root.Length == 0)
        {
            throw new InvalidOperationException("Choose a Git repository for comparison.");
        }

        var head = await Snapshot.FindHeadAsync(root, token).ConfigureAwait(false);
        var branch = await Git.RunAsync(root, ["symbolic-ref", "--quiet", "HEAD"], token).ConfigureAwait(false);
        if (head.Length == 0 || !branch.IsSuccess)
        {
            throw new InvalidOperationException("Check out a branch with a commit before comparing agents.");
        }

        var status = await Git.ReadAsync(root, ["status", "--porcelain", "--untracked-files=normal", "--ignore-submodules=none"], token).ConfigureAwait(false);
        if (status.Length != 0)
        {
            throw new InvalidOperationException("The source has local changes. Commit or move them before continuing.");
        }

        return new() { Folder = root, ComparisonBase = $"{head} {branch.Output.TrimEnd()}" };
    }

    /// <summary>Ensures all candidates start from the captured branch and commit.</summary>
    /// <param name="root">The source checkout.</param>
    /// <param name="expected">The captured source identity.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The original revision.</returns>
    /// <exception cref="InvalidOperationException">The source changed.</exception>
    internal static async Task<string> RequireBaseAsync(string root, string expected, CancellationToken token)
    {
        var source = await PrepareAsync(root, token).ConfigureAwait(false);
        if (source.ComparisonBase != expected)
        {
            throw new InvalidOperationException("The source branch or commit changed. Return to the original revision or start another comparison.");
        }

        return source.ComparisonBase[..source.ComparisonBase.IndexOf(' ')];
    }

    /// <summary>Snapshots committed and local edits without touching the candidate index.</summary>
    /// <param name="root">The source checkout.</param>
    /// <param name="command">The verified worktree and optional reviewed tree.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The complete preview or the staged result.</returns>
    /// <exception cref="InvalidOperationException">A candidate changed or cannot be reviewed safely.</exception>
    internal static async Task<ProjectAnswer> RunAsync(string root, ProjectCommand command, CancellationToken token)
    {
        var revision = ReadRevision(command.ComparisonBase);
        var ancestry = await Git.RunAsync(command.Target, ["merge-base", "--is-ancestor", revision, "HEAD"], token).ConfigureAwait(false);
        if (!ancestry.IsSuccess)
        {
            throw new InvalidOperationException("The candidate no longer descends from the comparison revision.");
        }

        var snapshot = await Snapshot.RecordAsync(command.Target, revision, token).ConfigureAwait(false);
        var tree = await Git.ReadAsync(root, ["rev-parse", $"{snapshot}^{{tree}}"], token).ConfigureAwait(false);
        string[] diff = ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--src-prefix=a/", "--dst-prefix=b/"];
        var preview = await Git.ReadAsync(root, [.. diff, revision, tree, "--"], token).ConfigureAwait(false);
        if (preview.Length > MaxPreview)
        {
            throw new InvalidOperationException("The diff is too large for a complete preview. Review the retained worktree directly.");
        }

        if (command.Action == ProjectAction.PreviewCandidate)
        {
            var check = await Git.RunAsync(root, [.. diff, "--check", revision, tree, "--"], token).ConfigureAwait(false);
            var report = check.IsSuccess ? "Git diff check passed." : $"Git diff check failed. {check.Output}{check.Problem}";
            const int ReportLimit = 4_000;
            var problem = await CheckSourceAsync(root, command.ComparisonBase, token).ConfigureAwait(false);
            return new()
            {
                Folder = command.Target,
                Text = preview,
                CandidateTree = tree,
                StagingProblem = problem,
                Verification = report.Length > ReportLimit ? $"{report.AsSpan(0, ReportLimit)}…" : report,
            };
        }

        if (command.Action != ProjectAction.ApplyCandidate || command.CandidateTree != tree || preview.Length == 0)
        {
            throw new InvalidOperationException("The candidate changed or has no changes. Refresh its preview before applying.");
        }

        var directory = Directory.CreateTempSubdirectory();
        var patch = Path.Combine(directory.FullName, "candidate.patch");
        try
        {
            _ = await Git.ReadAsync(root, [.. diff, "--binary", $"--output={patch}", revision, tree, "--"], token).ConfigureAwait(false);
            _ = await RequireBaseAsync(root, command.ComparisonBase, token).ConfigureAwait(false);
            _ = await Git.ReadAsync(root, ["apply", "--index", "--whitespace=nowarn", "--", patch], token).ConfigureAwait(false);
            return new() { Folder = root, Text = "Candidate staged. All worktrees were kept.", CandidateTree = tree };
        }
        finally
        {
            File.Delete(patch);
            directory.Delete();
        }
    }

    /// <summary>Allows a retained diff to be viewed after the source has advanced.</summary>
    /// <param name="identity">The original branch and commit.</param>
    /// <returns>A full hexadecimal object identifier.</returns>
    /// <exception cref="InvalidOperationException">The original revision is invalid.</exception>
    private static string ReadRevision(string identity)
    {
        const int Sha1Length = 40;
        const int Sha256Length = 64;
        var space = identity.IndexOf(' ');
        if (space is not (Sha1Length or Sha256Length) || !Repository.IsCommit(identity[..space]))
        {
            throw new InvalidOperationException("The original comparison commit is missing.");
        }

        return identity[..space];
    }

    /// <summary>Reports source drift independently from the immutable candidate diff.</summary>
    /// <param name="root">The original checkout.</param>
    /// <param name="expected">The original branch and commit.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>A reason to block staging or an empty string.</returns>
    private static async Task<string> CheckSourceAsync(string root, string expected, CancellationToken token)
    {
        try
        {
            _ = await RequireBaseAsync(root, expected, token).ConfigureAwait(false);
            return string.Empty;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }
}
