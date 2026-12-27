// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentGrid.Core.Contracts;
using AgentGrid.Review;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the review workflow without credentials, a live runner or a live repository.</summary>
internal sealed class PullReviewTests
{
    /// <summary>The approved head.</summary>
    private const string Sha = "1234567890123456789012345678901234567890";

    /// <summary>The opted-in repository.</summary>
    private const string Repo = "owner/repo";

    /// <summary>Two duplicate findings at one real addition.</summary>
    private const string Findings = """[{"path":"a.cs","line":9,"message":"look here"},{"path":"a.cs","line":9,"message":"duplicate"}]""";

    /// <summary>The expected delivery.</summary>
    private static readonly ReviewTarget Target = new(Repo, 1, Sha, false);

    /// <summary>Exercises the real CLI over a paired test host with a simulated agent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsesIsolatedClient()
    {
        const int DeadlineSeconds = 60;
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        node.Driver.Answers.Enqueue(Findings);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        var pairing = Path.Combine(node.Folder, "review-pairing.json");
        await File.WriteAllTextAsync(pairing, JsonSerializer.Serialize(node.Endpoint, JsonSerializerOptions.Web), stop.Token);
        var binary = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "agentgrid-node.exe" : "agentgrid-node");
        var client = new GridReview(binary, master.Catalog[0].Id, node.Folder, pairing);
        var answer = await client.AskAsync("Review this change", stop.Token);
        await Assert.That(answer).IsEqualTo(Findings);
        await Assert.That(node.Driver.Requests).HasSingleItem();
        await Assert.That(node.Driver.Requests.ToArray()[0].Permission).IsEqualTo(PermissionLevel.ReadOnly);
    }

    /// <summary>Rejects a fork before contacting the task host.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsForks()
    {
        await Assert.That(static () => ReviewTarget.Parse(static key => key switch
        {
            "REVIEW_SOURCE" => "attacker/fork",
            "REVIEW_NUMBER" => "1",
            "REVIEW_SHA" => Sha,
            "GITHUB_EVENT_NAME" => "pull_request_target",
            _ => Repo,
        })).Throws<InvalidOperationException>();
        using var handler = new ReviewApi { Repository = "other/fork" };
        using var client = Client(handler);
        var review = new PullReview(Target, client);
        await Assert.That(() => review.RunAsync(static (_, _) => Task.FromResult(Findings), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Writes).IsEmpty();
    }

    /// <summary>Checks a line after context and a deletion. Replaying the same delivery cannot duplicate notes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefreshesOnlyOwnNotes()
    {
        using var handler = new ReviewApi();
        using var client = Client(handler);
        var review = new PullReview(Target, client);
        _ = await review.RunAsync(static (_, _) => Task.FromResult(Findings), CancellationToken.None);
        await Assert.That(handler.Writes).HasSingleItem();
        var note = JsonNode.Parse(handler.Writes[0])!;
        await Assert.That((string?)note["commit_id"]).IsEqualTo(Sha);
        note["user"] = new JsonObject { ["login"] = "github-actions[bot]" };
        note["original_commit_id"] = Sha;
        const long CommentId = 17;
        note["id"] = CommentId;
        handler.Comments.Add(note);
        handler.Writes.Clear();
        _ = await review.RunAsync(static (_, _) => Task.FromResult(Findings), CancellationToken.None);
        await Assert.That(handler.Writes).IsEmpty();
        note["original_commit_id"] = "earlier";
        _ = await review.RunAsync(static (_, _) => Task.FromResult("[]"), CancellationToken.None);
        await Assert.That(handler.Writes).HasSingleItem();
        await Assert.That(handler.Writes[0]).EndsWith("/comments/17");
        note["user"]!["login"] = "human";
        handler.Writes.Clear();
        _ = await review.RunAsync(static (_, _) => Task.FromResult("[]"), CancellationToken.None);
        await Assert.That(handler.Writes).IsEmpty();
    }

    /// <summary>Untrusted changes reach only standard input. Workflow credentials cannot enter the CLI.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IsolatesUntrustedData()
    {
        var command = new GridReview("example", "agent", "/empty", "/pair").CreateCommand("submit", "task");
        await Assert.That(command.UseShellExecute).IsFalse();
        await Assert.That(command.Environment.ContainsKey("GITHUB_TOKEN")).IsFalse();
        await Assert.That(command.ArgumentList).Contains("ReadOnly");
        using var handler = new ReviewApi();
        using var client = Client(handler);
        var review = new PullReview(Target with { ProposeFix = true }, client);
        var patch = await review.RunAsync(static (text, _) => Task.FromResult(text.Contains("untrusted", StringComparison.Ordinal) ? "~~~\n![x](bad)" : string.Empty), CancellationToken.None);
        await Assert.That(patch).Contains("~~~~\n~~~\n![x](bad)\n~~~~");
        await Assert.That(handler.Writes).IsEmpty();
    }

    /// <summary>Do not post on unrelated lines or a newer revision.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsWrongLineOrHead()
    {
        using var handler = new ReviewApi();
        using var client = Client(handler);
        var review = new PullReview(Target, client);
        await Assert.That(() => review.RunAsync(static (_, _) => Task.FromResult(Findings.Replace('9', '8')), CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(() => review.RunAsync(
            (_, _) =>
            {
                handler.Head = "new head";
                return Task.FromResult(Findings);
            },
            CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Writes).IsEmpty();
    }

    /// <summary>Cancellation stops all pending writes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationStopsPublication()
    {
        using var handler = new ReviewApi();
        using var client = Client(handler);
        using var stop = new CancellationTokenSource();
        var review = new PullReview(Target, client);
        await Assert.That(() => review.RunAsync(
            async (_, _) =>
            {
                await stop.CancelAsync();
                return Findings;
            },
            stop.Token)).Throws<OperationCanceledException>();
        await Assert.That(handler.Writes).IsEmpty();
    }

    /// <summary>Creates a client isolated from the network.</summary>
    /// <param name="handler">The simulated API.</param>
    /// <returns>The client.</returns>
    private static HttpClient Client(ReviewApi handler) => new(handler, disposeHandler: false) { BaseAddress = new("https://api.example.org/") };

    /// <summary>Answers the exact requests used by the integration.</summary>
    private sealed class ReviewApi : HttpMessageHandler
    {
        /// <summary>Gets the source repository.</summary>
        internal string Repository { get; init; } = Repo;

        /// <summary>Gets or sets the current head.</summary>
        internal string Head { get; set; } = Sha;

        /// <summary>Gets existing comments.</summary>
        internal JsonArray Comments { get; } = [];

        /// <summary>Gets publication attempts.</summary>
        internal List<string> Writes { get; } = [];

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method != HttpMethod.Get)
            {
                Writes.Add(request.Content is null ? path : await request.Content.ReadAsStringAsync(cancellationToken));
                return new(HttpStatusCode.OK);
            }

            var json = Path.GetFileName(path) switch
            {
                "files" => """[{"filename":"a.cs","patch":"@@ -8,2 +8,2 @@\n context\n-old\n+untrusted"}]""",
                "comments" => Comments.ToJsonString(),
                _ => $$$$"""{"state":"open","head":{"sha":"{{{{Head}}}}","repo":{"full_name":"{{{{Repository}}}}"}},"base":{"repo":{"full_name":"{{{{Repo}}}}"}}}""",
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }
}
