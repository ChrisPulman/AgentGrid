// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;
using AgentGrid.App.Services.Repositories;

namespace AgentGrid.Tests;

/// <summary>Checks GitHub command boundaries before any authenticated process starts.</summary>
internal sealed class GitHubHubTests
{
    /// <summary>The AgentsSection fixture value.</summary>
    private const string AgentsSection = "Agents";

    /// <summary>The RunnersSection fixture value.</summary>
    private const string RunnersSection = "Runners";

    /// <summary>The PullRequestsSection fixture value.</summary>
    private const string PullRequestsSection = "Pull requests";

    /// <summary>The IssuesSection fixture value.</summary>
    private const string IssuesSection = "Issues";

    /// <summary>The ActionsSection fixture value.</summary>
    private const string ActionsSection = "Actions";

    /// <summary>The Revision fixture value.</summary>
    private const string Revision = "abc123";

    /// <summary>The workflow and agent base branch.</summary>
    private const string Branch = "main";

    /// <summary>Checks issue snapshots from the dedicated connection including the revision used for edits.</summary>
    /// <returns>The mapped item.</returns>
    [Test]
    internal async Task DedicatedIssues()
    {
        var response = JsonNode.Parse("""
            {"data":{"repository":{"issues":{"nodes":[
              {"number":42,"title":"Example","state":"OPEN","body":"Details","url":"https://github.com/owner/repo/issues/42","updatedAt":"abc123"}
            ]}}}}
            """);
        var items = GitHubHub.IssueItems(Repository(), response);
        await Assert.That(items.Count).IsEqualTo(1);
        await Assert.That(items[0].Id).IsEqualTo("42");
        await Assert.That(items[0].Detail).IsEqualTo("OPEN\nDetails");
        await Assert.That(items[0].Url.AbsoluteUri).IsEqualTo("https://github.com/owner/repo/issues/42");
        await Assert.That(items[0].Revision).IsEqualTo(Revision);
        await Assert.That(static () => GitHubHub.IssueItems(Repository(), null)).Throws<InvalidOperationException>();
    }

    /// <summary>Runner operations are separate from coding agent operations.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunnerActionsAreSeparateFromCodingAgents()
    {
        await Assert.That(GitHubHub.Actions(RunnersSection).Count).IsEqualTo(1);
        await Assert.That(GitHubHub.Actions(RunnersSection)[0].Name).IsEqualTo("Remove runner");
        await Assert.That(GitHubHub.Actions(AgentsSection).Count).IsEqualTo(1);
        await Assert.That(GitHubHub.Actions(AgentsSection)[0].Name).IsEqualTo("Start Copilot task");
        await Assert.That(GitHubHub.Actions(AgentsSection)[0].NeedsItem).IsFalse();
        await Assert.That(GitHubHub.Actions(RunnersSection)[0].NeedsItem).IsTrue();
    }

    /// <summary>Unknown sections and forged actions cannot invoke the CLI.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnsupportedActionBeforeAuthentication()
    {
        var repository = Repository();
        await Assert.That(GitHubHub.Actions("unknown")).IsEmpty();
        Func<Task> execution = () => GitHubHub.ExecuteAsync(
            repository,
            IssuesSection,
            new("Delete repository"),
            null,
            new(string.Empty, string.Empty, string.Empty),
            CancellationToken.None);
        await Assert.That(execution).Throws<ArgumentException>();
    }

    /// <summary>Commands requiring a selected resource cannot run without one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsMissingResourceBeforeAuthentication()
    {
        var repository = Repository();
        var action = new HubAction("Merge");
        Func<Task> execution = () => GitHubHub.ExecuteAsync(
            repository,
            PullRequestsSection,
            action,
            null,
            new(string.Empty, string.Empty, string.Empty),
            CancellationToken.None);
        await Assert.That(execution).Throws<InvalidOperationException>();
    }

    /// <summary>Merges and reviews are pinned to the revision shown in the UI.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PullRequestCommandsPinReviewedRevision()
    {
        var repository = Repository();
        var item = new HubItem("42", "Change", "Open", repository.Url, Revision);
        var values = new HubInputs("Reviewed", string.Empty, string.Empty);
        var merge = GitHubHub.Request(repository, PullRequestsSection, new("Squash merge"), item, values);
        var review = GitHubHub.Request(repository, PullRequestsSection, new("Approve", "Review comment"), item, values);
        await Assert.That(merge.Endpoint).IsEqualTo("repos/owner/repo/pulls/42/merge");
        await Assert.That(merge.Method).IsEqualTo("PUT");
        await Assert.That(merge.Body?["sha"]?.ToString()).IsEqualTo(Revision);
        await Assert.That(merge.Body?["merge_method"]?.ToString()).IsEqualTo("squash");
        await Assert.That(review.Body?["commit_id"]?.ToString()).IsEqualTo(Revision);
        await Assert.That(review.Body?["event"]?.ToString()).IsEqualTo("APPROVE");
    }

    /// <summary>Workflow dispatch preserves structured inputs and rejects selecting a run.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DispatchValidatesResourceKindAndJsonInputs()
    {
        var repository = Repository();
        var action = new HubAction("Dispatch workflow", "Branch", "Inputs (JSON object)");
        var item = new HubItem("workflow:12", "CI", "Active", repository.Url);
        var values = new HubInputs(Branch, "{\"environment\":\"staging\"}", string.Empty);
        var request = GitHubHub.Request(repository, ActionsSection, action, item, values);
        await Assert.That(request.Endpoint).IsEqualTo("repos/owner/repo/actions/workflows/12/dispatches");
        await Assert.That(request.Body?["ref"]?.ToString()).IsEqualTo(Branch);
        await Assert.That(request.Body?["inputs"]?["environment"]?.ToString()).IsEqualTo("staging");
        await Assert.That(() => GitHubHub.Request(repository, ActionsSection, action, item with { Id = "run:12" }, values)).Throws<InvalidOperationException>();
        await Assert.That(() => GitHubHub.Request(repository, ActionsSection, action, item, values with { Second = "[]" })).Throws<ArgumentException>();
    }

    /// <summary>Copilot assignment uses the additive endpoint and repository-scoped agent input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopilotAssignmentPreservesExistingAssignees()
    {
        var repository = Repository();
        var item = new HubItem("42", "Issue", "Open", repository.Url);
        var action = new HubAction("Assign Copilot", "Base branch", "Instructions");
        var request = GitHubHub.Request(repository, IssuesSection, action, item, new(Branch, "Add tests", string.Empty));
        await Assert.That(request.Method).IsEqualTo("POST");
        await Assert.That(request.Endpoint).IsEqualTo("repos/owner/repo/issues/42/assignees");
        await Assert.That(request.Body?["agent_assignment"]?["target_repo"]?.ToString()).IsEqualTo("owner/repo");
        await Assert.That(request.Body?["assignees"]?[0]?.ToString()).IsEqualTo("copilot-swe-agent[bot]");
    }

    /// <summary>Creates an inert repository fixture.</summary>
    /// <returns>The fixture.</returns>
    private static HostedRepository Repository() => new("GitHub", "owner", string.Empty, "repo", "account", new("https://github.com/owner/repo"));
}
