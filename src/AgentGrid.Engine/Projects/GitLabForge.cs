// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Reviews merge requests through the selected GitLab CLI account.</summary>
/// <param name="call">The account-bound command runner.</param>
internal sealed partial class GitLabForge(ForgeCall call) : IForgeAdapter
{
    /// <summary>The request resource name.</summary>
    private const string Requests = "merge_requests";

    /// <summary>The raw string API parameter option.</summary>
    private const string RawField = "--raw-field";

    /// <summary>The typed API parameter option.</summary>
    private const string Field = "--field";

    /// <summary>The default source control merge method.</summary>
    private const string Merge = "merge";

    /// <summary>The squash merge method.</summary>
    private const string Squash = "squash";

    /// <summary>Lists all open requests within the bounded review budget.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The open requests.</returns>
    public async Task<ForgeChange[]> ListAsync(ForgeTarget target, CancellationToken token)
    {
        var items = await PagesAsync(target, $"{Project(target)}/{Requests}?state=opened&scope=all", token).ConfigureAwait(false);
        List<ForgeChange> changes = [];
        foreach (var item in items)
        {
            changes.Add(Change(item));
        }

        return [.. changes];
    }

    /// <summary>Loads a fresh request, branch identities, checks and discussions.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="number">The project-local request number.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The complete bounded review.</returns>
    /// <exception cref="InvalidOperationException">The response identifies a different merge request.</exception>
    /// <exception cref="InvalidOperationException">The response belongs to another change.</exception>
    public async Task<ForgeReview> ReadAsync(ForgeTarget target, int number, CancellationToken token)
    {
        var path = Request(target, number);
        using var document = await GetAsync(target, $"{path}?with_merge_status_recheck=true", token).ConfigureAwait(false);
        var item = document.RootElement;
        var change = Change(item);
        if (change.Number != number)
        {
            throw new InvalidOperationException("GitLab returned a different merge request. Refresh the review.");
        }

        var basis = await BranchAsync(target, change.Target, token).ConfigureAwait(false);
        List<ForgeSignal> signals = [];
        await ChecksAsync(target, item, signals, token).ConfigureAwait(false);
        await DiscussionsAsync(target, path, change.Url, signals, token).ConfigureAwait(false);
        var gate = Gate(item, change, signals);
        if (!change.Fork && change.Head != await BranchAsync(target, change.Branch, token).ConfigureAwait(false))
        {
            gate = "The source branch moved. Refresh the request.";
        }

        return new(change, basis, gate, [.. signals]);
    }

    /// <summary>Publishes edited request details after verifying the pushed source commit.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="branch">The published source branch.</param>
    /// <param name="head">The reviewed source commit.</param>
    /// <param name="basis">The target branch name.</param>
    /// <param name="title">The edited title.</param>
    /// <param name="body">The edited description.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The created request URL.</returns>
    /// <exception cref="InvalidOperationException">Publication inputs or source identity are invalid.</exception>
    public async Task<string> PublishAsync(ForgeTarget target, string branch, string head, string basis, string title, string body, CancellationToken token)
    {
        GitAttribution.Validate(title);
        GitAttribution.Validate(body);
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(basis) || branch == basis)
        {
            throw new InvalidOperationException("Choose a title and a different target branch before publishing.");
        }

        if (head.Length == 0 || await BranchAsync(target, branch, token).ConfigureAwait(false) != head)
        {
            throw new InvalidOperationException("The published source branch changed. Review publication again.");
        }

        _ = await BranchAsync(target, basis, token).ConfigureAwait(false);
        string[] arguments =
        [
            "api", "--hostname", target.Host, "--method", "POST", $"{Project(target)}/{Requests}",
            RawField, $"source_branch={branch}", RawField, $"target_branch={basis}",
            RawField, $"title={title}", RawField, $"description={body}",
        ];
        using var created = Parse(await call(target, arguments, token).ConfigureAwait(false));
        return Required(created.RootElement, "web_url");
    }

    /// <summary>Merges only the reviewed source commit through GitLab's normal protection checks.</summary>
    /// <param name="target">The selected account and project.</param>
    /// <param name="review">The fresh reviewed state.</param>
    /// <param name="method">Merge or squash.</param>
    /// <param name="token">Cancels API requests.</param>
    /// <returns>The pending remote operation.</returns>
    /// <exception cref="InvalidOperationException">The request is blocked or the merge strategy is unsupported.</exception>
    public async Task MergeAsync(ForgeTarget target, ForgeReview review, string method, CancellationToken token)
    {
        GitAttribution.Validate(review.Change.Title);
        if (review.Gate.Length != 0 || review.Change.Head.Length == 0)
        {
            throw new InvalidOperationException("Refresh the request and resolve its merge gates before merging.");
        }

        if (method is not (Merge or Squash))
        {
            throw new InvalidOperationException("GitLab supports merge or squash here. Its project settings control the merge strategy.");
        }

        string[] arguments =
        [
            "api", "--hostname", target.Host, "--method", "PUT", $"{Request(target, review.Change.Number)}/{Merge}",
            RawField, $"sha={review.Change.Head}", Field, $"squash={(method == Squash ? "true" : "false")}",
            Field, "auto_merge=false", Field, "should_remove_source_branch=false",
            RawField, $"merge_commit_message={review.Change.Title}", RawField, $"squash_commit_message={review.Change.Title}",
        ];
        using var result = Parse(await call(target, arguments, token).ConfigureAwait(false));
        if (Text(result.RootElement, "state") != "merged")
        {
            throw new InvalidOperationException("GitLab did not confirm a completed merge. Refresh its current state before continuing.");
        }
    }
}
