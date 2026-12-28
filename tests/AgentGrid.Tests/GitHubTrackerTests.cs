// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.App.Services.Trackers;

namespace AgentGrid.Tests;

/// <summary>Verifies GitHub board scope and conservative issue writes with an offline transport.</summary>
internal sealed class GitHubTrackerTests
{
    /// <summary>Length of the temporary test credential.</summary>
    private const int SecretLength = 32;

    /// <summary>A shared test value.</summary>
    private const string IssueId = "I_1";

    /// <summary>A shared test value.</summary>
    private const string Body = "Body";

    /// <summary>A shared test value.</summary>
    private const string ChangedTitle = "After";

    /// <summary>A shared test value.</summary>
    private const string Revision = "revision-1";

    /// <summary>A shared test value.</summary>
    private const string Failure = "failure";

    /// <summary>An issue snapshot from the configured repository.</summary>
    private const string Issue = """
        {"__typename":"Issue","id":"I_1","number":7,"title":"Before","body":"Body","updatedAt":"revision-1",
         "url":"https://github.com/owner/repo/issues/7","repository":{"nameWithOwner":"owner/repo"}}
        """;

    /// <summary>The configured repository project.</summary>
    private static readonly TrackerAccount _account = new(TrackerKind.GitHub, "organization:owner/repo:2", RandomNumberGenerator.GetHexString(SecretLength), string.Empty, string.Empty);

    /// <summary>Reads every project page and preserves its Status field.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ReadsAllPagesAndStatus()
    {
        using var handler = new Responses(Page(Issue, true), Page(Issue.Replace(IssueId, "I_2", StringComparison.Ordinal), false));
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        var items = await tracker.ReadAsync(_account, CancellationToken.None);
        const int ExpectedItems = 2;
        await Assert.That(items.Length).IsEqualTo(ExpectedItems);
        await Assert.That(items[0].Status).IsEqualTo("In Progress");
        await Assert.That(items[1].Id).IsEqualTo("I_2");
        await Assert.That(handler.Requests[1]).Contains("next-page");
        await Assert.That(handler.Authorization).IsEqualTo($"Bearer {_account.Secret}");
    }

    /// <summary>Skips another repository, pull requests, drafts and deleted content.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ExcludesItemsOutsideRepositoryIssueScope()
    {
        using var handler = new Responses(Page(Issue.Replace("owner/repo", "other/repo", StringComparison.Ordinal), false), Page("null", false), Page("""{"__typename":"PullRequest"}""", false));
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        await Assert.That((await tracker.ReadAsync(_account, CancellationToken.None)).Length).IsEqualTo(0);
        await Assert.That((await tracker.ReadAsync(_account, CancellationToken.None)).Length).IsEqualTo(0);
        await Assert.That((await tracker.ReadAsync(_account, CancellationToken.None)).Length).IsEqualTo(0);
    }

    /// <summary>A stale revision cannot produce a mutation.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RejectsStaleEditBeforeMutation()
    {
        using var handler = new Responses(Page(Issue, false));
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        await Assert.That(() => tracker.WriteAsync(_account, new(IssueId, ChangedTitle, Body, "old"), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
        await Assert.That(handler.Requests[0]).DoesNotContain("mutation");
    }

    /// <summary>Removing project membership prevents an edit even with a known issue ID.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RejectsRemovedMembershipBeforeMutation()
    {
        using var handler = new Responses(Page("null", false));
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        await Assert.That(() => tracker.WriteAsync(_account, new(IssueId, ChangedTitle, Body, Revision), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    /// <summary>An approved edit changes only title and body on the revalidated issue.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task EditsRevalidatedIssue()
    {
        using var handler = new Responses(Page(Issue, false), Mutation("updateIssue"));
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        var result = await tracker.WriteAsync(_account, new(IssueId, ChangedTitle, Body, Revision), CancellationToken.None);
        await Assert.That(result.Id).IsEqualTo(IssueId);
        await Assert.That(handler.Requests[1]).Contains("updateIssue").And.Contains(ChangedTitle);
        await Assert.That(handler.Requests[1]).DoesNotContain("repositoryId");
    }

    /// <summary>Partial create success never automatically produces a second repository issue.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task BlocksDuplicateAfterProjectAttachFailure()
    {
        const string lookup = """{"data":{"repository":{"id":"R_1"},"organization":{"projectV2":{"id":"P_1"}}}}""";
        using var handler = new Responses(lookup, Mutation("createIssue"), Failure, lookup);
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        TrackerDraft draft = new(string.Empty, "New", Body, string.Empty);
        await Assert.That(() => tracker.WriteAsync(_account, draft, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => tracker.WriteAsync(_account, draft, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Requests.FindAll(static request => request.Contains("createIssue", StringComparison.Ordinal)).Count).IsEqualTo(1);
    }

    /// <summary>Rejects malformed targets without sending credentials.</summary>
    /// <param name="target">The invalid target.</param>
    /// <returns>The checks.</returns>
    [Test]
    [Arguments("organization:owner/repo:0")]
    [Arguments("https://example.com")]
    [Arguments("user:owner/repo:2){malicious}")]
    [Arguments("user:owner/repo/extra:2")]
    internal async Task ValidatesTargetBeforeRequest(string target)
    {
        using var handler = new Responses();
        using var client = handler.CreateClient();
        var tracker = new GitHubTracker(new(client));
        await Assert.That(() => tracker.ReadAsync(_account with { Target = target }, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(handler.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Builds one project response.</summary>
    /// <param name="content">Issue content.</param>
    /// <param name="next">Whether another page exists.</param>
    /// <returns>The JSON response.</returns>
    private static string Page(string content, bool next) => $$$$$$$"""
        {"data":{"organization":{"projectV2":{"id":"P_1","items":{
          "nodes":[{"id":"PV_1","fieldValueByName":{"name":"In Progress"},"content":{{{{{{{content}}}}}}}}],
          "pageInfo":{"hasNextPage":{{{{{{{(next ? "true" : "false")}}}}}}},"endCursor":"next-page"}}}}}}
        """;

    /// <summary>Builds one mutation response.</summary>
    /// <param name="operation">The mutation name.</param>
    /// <returns>The JSON response.</returns>
    private static string Mutation(string operation) => $$$$$"""
        {"data":{"{{{{{operation}}}}}":{"issue":{{{{{Issue}}}}}}}}
        """;

    /// <summary>An offline sequence of GitHub responses.</summary>
    /// <param name="responses">Response bodies, or failure for a server error.</param>
    private sealed class Responses(params string[] responses) : HttpMessageHandler
    {
        /// <summary>Gets the captured request bodies.</summary>
        internal List<string> Requests { get; } = [];

        /// <summary>Gets the latest authorization header.</summary>
        internal string Authorization { get; private set; } = string.Empty;

        /// <summary>Creates a client scoped to this offline response fixture.</summary>
        /// <returns>The test client.</returns>
        internal HttpClient CreateClient() => new(this, false);

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString() ?? string.Empty;
            var body = responses[Requests.Count];
            Requests.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new(body == Failure ? HttpStatusCode.InternalServerError : HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
