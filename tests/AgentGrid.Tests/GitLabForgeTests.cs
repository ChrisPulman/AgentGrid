// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests;

/// <summary>Exercises GitLab account routing, review gates and guarded remote writes.</summary>
internal sealed class GitLabForgeTests
{
    /// <summary>The change ID.</summary>
    private const int ChangeId = 7;

    /// <summary>The current source revision.</summary>
    private const string Head = "1111111111111111111111111111111111111111";

    /// <summary>The current target revision.</summary>
    private const string Basis = "2222222222222222222222222222222222222222";

    /// <summary>The web address shown in reviews.</summary>
    private const string Address = "https://gitlab.com/group/sub/project/-/merge_requests/7";

    /// <summary>The successful response state.</summary>
    private const string Mergeable = "mergeable";

    /// <summary>The source branch name.</summary>
    private const string Topic = "feature/review";

    /// <summary>The target branch name.</summary>
    private const string Main = "main";

    /// <summary>The chosen signed-in account.</summary>
    private static readonly ForgeTarget _target = new(true, "gitlab.com", "group/sub/project", "reviewer", "https://gitlab.com/group/sub/project.git");

    /// <summary>Returns a complete ready review for the selected account and exact target revision.</summary>
    /// <returns>The adapter assertions.</returns>
    [Test]
    internal async Task ReadsReadyRequest()
    {
        var fake = new Api();
        var review = await new GitLabForge(fake.CallAsync).ReadAsync(_target, ChangeId, CancellationToken.None);
        var listing = await new GitLabForge(new Api { Listings = $"[{Detail(Mergeable, true)}]" }.CallAsync).ListAsync(_target, CancellationToken.None);
        await Assert.That(review.Change).IsEqualTo(listing[0]);
        await Assert.That(review.Base).IsEqualTo(Basis);
        await Assert.That(review.Gate).IsEmpty();
        await Assert.That(review.Change.Branch).IsEqualTo(Topic);
        await Assert.That(review.Signals).HasSingleItem();
        await Assert.That(review.Signals[0].Name).IsEqualTo("Pipeline");
        foreach (var request in fake.Calls)
        {
            await Assert.That(request[0]).IsEqualTo("api");
            await Assert.That(request[1]).IsEqualTo("--hostname");
            await Assert.That(request[2]).IsEqualTo(_target.Host);
        }
    }

    /// <summary>Blocks every server-reported non-ready merge state and unknown permissions.</summary>
    /// <param name="status">The GitLab merge state.</param>
    /// <param name="canMerge">The current account's permission.</param>
    /// <returns>The gate assertion.</returns>
    [Test]
    [Arguments("checking", true)]
    [Arguments("not_approved", true)]
    [Arguments("need_rebase", true)]
    [Arguments("discussions_not_resolved", true)]
    [Arguments("mergeable", false)]
    [Arguments("", true)]
    internal async Task ServerGateBlocksMerge(string status, bool canMerge)
    {
        var fake = new Api { Detail = Detail(status, canMerge) };
        var adapter = new GitLabForge(fake.CallAsync);
        var review = await adapter.ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(review.Gate).IsNotEmpty();
        var before = fake.Calls.Count;
        await Assert.That(() => adapter.MergeAsync(_target, review, "merge", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(fake.Calls.Count).IsEqualTo(before);
    }

    /// <summary>Exposes failed jobs and unresolved comments for targeted follow-up.</summary>
    /// <returns>The check and discussion assertions.</returns>
    [Test]
    internal async Task ReadsFailureAndThreadEvidence()
    {
        var fake = new Api
        {
            Jobs = """[{"name":"tests","status":"failed","stage":"verify","failure_reason":"script_failure","web_url":"https://gitlab.com/jobs/8"}]""",
            Discussions = """
                [{"notes":[{"id":9,"body":"Handle cancellation","resolvable":true,"resolved":false,"author":{"username":"reviewer"},"position":{"new_path":"src/Run.cs","new_line":12}}]}]
                """,
        };
        var review = await new GitLabForge(fake.CallAsync).ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(review.Gate).IsNotEmpty();
        await Assert.That(review.Signals[1].Detail).Contains("script_failure");
        await Assert.That(review.Signals[1].Failed).IsTrue();
        await Assert.That(review.Signals[2].Thread).IsTrue();
        await Assert.That(review.Signals[2].Detail).Contains("src/Run.cs:12").And.Contains("Handle cancellation");
        await Assert.That(review.Signals[2].Url).IsEqualTo($"{Address}#note_9");
    }

    /// <summary>Rejects incomplete discussion paging instead of treating missing comments as resolved.</summary>
    /// <returns>The pagination assertion.</returns>
    [Test]
    internal async Task RefusesIncompleteDiscussions()
    {
        var fake = new Api { Discussions = FullPage("{\"notes\":[]}") };
        await Assert.That(() => new GitLabForge(fake.CallAsync).ReadAsync(_target, ChangeId, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Respects optional jobs while retaining their failure evidence for a follow-up.</summary>
    /// <param name="state">The allowed job's current status.</param>
    /// <returns>The policy and evidence assertions.</returns>
    [Test]
    [Arguments("failed")]
    [Arguments("manual")]
    internal async Task RespectsOptionalJobs(string state)
    {
        var fake = new Api { Jobs = $$"""[{"name":"optional check","status":"{{state}}","allow_failure":true}]""" };
        var review = await new GitLabForge(fake.CallAsync).ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(review.Gate).IsEmpty();
        await Assert.That(review.Signals[1].State).IsEqualTo("optional");
        await Assert.That(review.Signals[1].Detail).Contains(state);
        await Assert.That(review.Signals[1].Failed).IsEqualTo(state == "failed");
    }

    /// <summary>Reports a changed source branch even when the earlier request status was mergeable.</summary>
    /// <returns>The stale source assertion.</returns>
    [Test]
    internal async Task DetectsChangedSource()
    {
        var review = await new GitLabForge(new Api { Source = Basis }.CallAsync).ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(review.Gate).Contains("source branch moved");
    }

    /// <summary>Lists a stack spanning two pages while preserving literal branch names.</summary>
    /// <returns>The navigation and pagination assertions.</returns>
    [Test]
    internal async Task ListsAllPages()
    {
        var fake = new Api { Listings = FullPage(Detail(Mergeable, true)) };
        var changes = await new GitLabForge(fake.CallAsync).ListAsync(_target, CancellationToken.None);
        const int pageSize = 100;
        await Assert.That(changes.Length).IsEqualTo(pageSize);
        await Assert.That(changes[0].Branch).IsEqualTo(Topic);
        await Assert.That(fake.Calls[^1][^1]).Contains("page=2");
    }

    /// <summary>Publication preserves edited text and checks the source SHA before any POST.</summary>
    /// <param name="matching">Whether the remote source still matches the preview.</param>
    /// <returns>The publication assertions.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task PublishesOnlyReviewedHead(bool matching)
    {
        const string title = "feat: review requests";
        const string body = "First line\nSecond line with `literal` content";
        var fake = new Api { Source = matching ? Head : Basis };
        var adapter = new GitLabForge(fake.CallAsync);
        if (!matching)
        {
            await Assert.That(() => adapter.PublishAsync(_target, Topic, Head, Main, title, body, CancellationToken.None)).Throws<InvalidOperationException>();
            await Assert.That(fake.Calls).HasSingleItem();
            return;
        }

        var url = await adapter.PublishAsync(_target, Topic, Head, Main, title, body, CancellationToken.None);
        await Assert.That(url).IsEqualTo(Address);
        await Assert.That(fake.Calls[^1]).Contains($"title={title}").And.Contains($"description={body}").And.Contains("POST");
    }

    /// <summary>Preserves the source branch and supplies GitLab's optimistic source guard.</summary>
    /// <param name="method">The selected merge method.</param>
    /// <returns>The merge argument assertions.</returns>
    [Test]
    [Arguments("merge")]
    [Arguments("squash")]
    [Arguments("rebase")]
    internal async Task MergeUsesSourceGuard(string method)
    {
        var fake = new Api();
        var adapter = new GitLabForge(fake.CallAsync);
        var review = await adapter.ReadAsync(_target, ChangeId, CancellationToken.None);
        var before = fake.Calls.Count;
        if (method == "rebase")
        {
            await Assert.That(() => adapter.MergeAsync(_target, review, method, CancellationToken.None)).Throws<InvalidOperationException>();
            await Assert.That(fake.Calls.Count).IsEqualTo(before);
            return;
        }

        await adapter.MergeAsync(_target, review, method, CancellationToken.None);
        var arguments = fake.Calls[^1];
        await Assert.That(arguments).Contains($"sha={Head}").And.Contains("PUT").And.Contains("auto_merge=false").And.Contains("should_remove_source_branch=false");
        await Assert.That(arguments).Contains(method == "squash" ? "squash=true" : "squash=false");
    }

    /// <summary>Builds a fully specified single merge request fixture.</summary>
    /// <param name="status">The server-reported merge state.</param>
    /// <param name="canMerge">The account permission.</param>
    /// <returns>The JSON API object.</returns>
    private static string Detail(string status, bool canMerge) => $$$"""
        {"iid":7,"title":"Review","source_branch":"{{{Topic}}}","target_branch":"{{{Main}}}","web_url":"{{{Address}}}","sha":"{{{Head}}}",
        "source_project_id":1,"target_project_id":1,"state":"opened","draft":false,"blocking_discussions_resolved":true,
        "detailed_merge_status":"{{{status}}}","user":{"can_merge":{{{(canMerge ? "true" : "false")}}} },
        "head_pipeline":{"id":4,"project_id":1,"status":"success","sha":"{{{Head}}}","web_url":"https://gitlab.com/pipelines/4"} }
        """;

    /// <summary>Builds one full API page to exercise continuation and bounded reads.</summary>
    /// <param name="item">The item repeated in the page.</param>
    /// <returns>The JSON array.</returns>
    private static string FullPage(string item)
    {
        const int pageSize = 100;
        var text = new StringBuilder("[");
        for (var index = 0; index < pageSize; index++)
        {
            if (index > 0)
            {
                _ = text.Append(',');
            }

            _ = text.Append(item);
        }

        return text.Append(']').ToString();
    }

    /// <summary>A bounded API fixture that records account-bound CLI arguments.</summary>
    private sealed class Api
    {
        /// <summary>The GitLab project path.</summary>
        private const string ProjectPath = "projects/group%2Fsub%2Fproject";

        /// <summary>The inspected merge request.</summary>
        private const string RequestPath = $"{ProjectPath}/merge_requests/7";

        /// <summary>Gets the issued CLI requests.</summary>
        internal List<string[]> Calls { get; } = [];

        /// <summary>Gets or sets the request detail response.</summary>
        internal string Detail { get; init; } = GitLabForgeTests.Detail(Mergeable, true);

        /// <summary>Gets or sets the current remote source commit.</summary>
        internal string Source { get; init; } = Head;

        /// <summary>Gets or sets the pipeline jobs.</summary>
        internal string Jobs { get; init; } = "[]";

        /// <summary>Gets or sets the merge request discussions.</summary>
        internal string Discussions { get; init; } = "[]";

        /// <summary>Gets or sets the initial list page.</summary>
        internal string Listings { get; init; } = "[]";

        /// <summary>Returns deterministic API data without a network request.</summary>
        /// <param name="target">The selected account and project.</param>
        /// <param name="arguments">The CLI argument array.</param>
        /// <param name="token">The cancellation token.</param>
        /// <returns>The matching JSON response.</returns>
        internal Task<string> CallAsync(ForgeTarget target, string[] arguments, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(target);
            Calls.Add(arguments);
            var path = arguments[5];
            if (arguments[4] != "GET")
            {
                return Task.FromResult(arguments[4] == "PUT" ? "{\"state\":\"merged\"}" : $"{{\"web_url\":\"{Address}\"}}");
            }

            return Task.FromResult(Read(path));
        }

        /// <summary>Routes read fixtures using their literal API resource path.</summary>
        /// <param name="path">The API resource.</param>
        /// <returns>The bounded response.</returns>
        private string Read(string path)
        {
            if (path.StartsWith($"{RequestPath}?", StringComparison.Ordinal))
            {
                return Detail;
            }

            if (path.Contains("/discussions?", StringComparison.Ordinal))
            {
                return Discussions;
            }

            if (path.Contains("/jobs?", StringComparison.Ordinal))
            {
                return Jobs;
            }

            if (path.Contains("/repository/branches/", StringComparison.Ordinal))
            {
                var head = path.EndsWith(Main, StringComparison.Ordinal) ? Basis : Source;
                return $"{{\"commit\":{{\"id\":\"{head}\"}}}}";
            }

            return path.EndsWith("page=1", StringComparison.Ordinal) ? Listings : "[]";
        }
    }
}
