// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Previews and publishes one reviewed branch without rewriting a remote ref.</summary>
internal static partial class ForgeBranches
{
    /// <summary>The local branch namespace.</summary>
    private const string Heads = "refs/heads/";

    /// <summary>The command that resolves object identities.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The configuration command.</summary>
    private const string Config = "config";

    /// <summary>The only supported named remote.</summary>
    private const string Origin = "origin";

    /// <summary>Builds editable review details from committed changes against a live remote base.</summary>
    /// <param name="root">The exact checkout root.</param>
    /// <param name="target">The reviewed origin and account.</param>
    /// <param name="basis">A target branch or empty for the remote default.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The immutable source and target with editable details.</returns>
    /// <exception cref="InvalidOperationException">The branch or destination is unsafe.</exception>
    internal static async Task<ForgeDraft> GenerateAsync(string root, ForgeTarget target, string basis, CancellationToken token)
    {
        await RequireDestinationAsync(root, target, token).ConfigureAwait(false);
        await RequireCleanAsync(root, token).ConfigureAwait(false);
        var branch = await GroupBranches.ReadAsync(root, token).ConfigureAwait(false);
        await RequireBranchAsync(root, branch, token).ConfigureAwait(false);
        var live = await ReadAsync(root, ["ls-remote", "--symref", "--", target.Url, "HEAD", $"{Heads}{basis}"], token).ConfigureAwait(false);
        basis = basis.Length == 0 ? DefaultBranch(live) : basis;
        await RequireBranchAsync(root, basis, token).ConfigureAwait(false);
        if (branch == basis)
        {
            throw new InvalidOperationException("Choose a topic branch distinct from the target branch.");
        }

        var remote = await RemoteAsync(root, target, basis, token).ConfigureAwait(false);
        _ = await ReadAsync(root, ["cat-file", "-e", $"{remote}^{{commit}}"], token).ConfigureAwait(false);
        var head = await ReadAsync(root, [Revision, "--verify", "HEAD^{commit}"], token).ConfigureAwait(false);
        await GitPublication.VerifyAsync(root, remote, head, token).ConfigureAwait(false);
        var commits = await ReadAsync(root, ["log", "--format=%h %s", "-50", $"{remote}..{head}", "--"], token).ConfigureAwait(false);
        if (commits.Length == 0)
        {
            throw new InvalidOperationException("The branch has no commits to publish against this target.");
        }

        var title = await ReadAsync(root, ["log", "-1", "--format=%s", head, "--"], token).ConfigureAwait(false);
        var body = Details(commits);
        GitAttribution.Validate(title);
        GitAttribution.Validate(body);
        return new(branch, head, basis, remote, title, body);
    }

    /// <summary>Rechecks reviewed endpoints and pushes only the selected commit and branch.</summary>
    /// <param name="root">The exact checkout root.</param>
    /// <param name="target">The reviewed destination.</param>
    /// <param name="draft">The source and base that were displayed.</param>
    /// <param name="token">Stops publication.</param>
    /// <returns>The completed branch publication.</returns>
    /// <exception cref="InvalidOperationException">The review changed or the push was rejected.</exception>
    internal static async Task PushAsync(string root, ForgeTarget target, ForgeDraft draft, CancellationToken token)
    {
        var current = await GenerateAsync(root, target, draft.Target, token).ConfigureAwait(false);
        if (current.Branch != draft.Branch || current.Head != draft.Head || current.Base != draft.Base)
        {
            throw new InvalidOperationException("The branch or target changed. Generate and review the publication again.");
        }

        _ = (await Git.PublishAsync(
            root,
            ["-c", "push.followTags=false", "-c", "push.recurseSubmodules=no", "push", "--no-follow-tags", "--recurse-submodules=no", "--", target.Url, $"{draft.Head}:{Heads}{draft.Branch}"],
            token).ConfigureAwait(false)).Require();
    }

    /// <summary>Creates the editable pull request template using bounded commit subjects.</summary>
    /// <param name="commits">The reviewed commit summaries.</param>
    /// <returns>The generated description.</returns>
    private static string Details(string commits) =>
        $"## What kind of change does this PR introduce?\n\nDescribe the change.\n\n## What is the new behavior?\n\n{commits}\n\n"
        + "## What is the current behavior?\n\nDescribe the previous behavior.\n\n## Checklist\n\n"
        + "- [ ] Tests have been added or updated (for bug fixes / features)\n- [ ] Docs have been added or updated (for bug fixes / features)\n"
        + "- [ ] Changes target the main branch\n- [ ] PR title follows [Conventional Commits](https://www.conventionalcommits.org/)\n\n## Additional information\n";
}
