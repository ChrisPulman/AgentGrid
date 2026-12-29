// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests;

/// <summary>Checks GitHub protocol fixtures, incomplete reviews and conditional writes.</summary>
internal sealed class GitHubForgeTests
{
    /// <summary>The change ID.</summary>
    private const int ChangeId = 7;

    /// <summary>The source branch.</summary>
    private const string Topic = "topic";

    /// <summary>The fixture's current source object.</summary>
    private const string Head = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    /// <summary>The fixture's current target object.</summary>
    private const string Basis = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    /// <summary>The selected repository and account.</summary>
    private static readonly ForgeTarget _target = new(false, "github.com", "owner/project", "reviewer", "https://github.com/owner/project.git");

    /// <summary>Server gates, unfinished work and pagination all prevent merging.</summary>
    /// <param name="variant">The remote state to exercise.</param>
    /// <returns>The complete review checks.</returns>
    [Test]
    [Arguments("ready")]
    [Arguments("blocked")]
    [Arguments("pending")]
    [Arguments("failed")]
    [Arguments("thread")]
    [Arguments("pages")]
    [Arguments("comments")]
    [Arguments("checks")]
    [Arguments("review")]
    internal async Task ReadsRequirementsAndEvidence(string variant)
    {
        var fixture = Response(variant);
        string[] sent = [];
        var adapter = new GitHubForge((_, arguments, _) =>
        {
            sent = arguments;
            return Task.FromResult(fixture);
        });
        var result = await adapter.ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(result.Change.Head).IsEqualTo(Head);
        await Assert.That(result.Base).IsEqualTo(Basis);
        await Assert.That(result.Gate.Length == 0).IsEqualTo(variant == "ready");
        await Assert.That(sent).Contains("--hostname").And.Contains(_target.Host);
        await Assert.That(result.Signals[0].Detail).Contains("Check the result");
        await Assert.That(result.Signals[0].Thread).IsTrue();
        await Assert.That(result.Signals[1].Detail).Contains("Compiler result");
        await Assert.That(result.Signals[1].Failed).IsEqualTo(variant == "failed");
    }

    /// <summary>List and inspection records describe exactly the same source and destination.</summary>
    /// <returns>The stale comparison compatibility check.</returns>
    [Test]
    internal async Task ListAndInspectionIdentitiesMatch()
    {
        const string listing = $$"""
            [{"number":7,"title":"Review","html_url":"https://github.com/owner/project/pull/7","draft":false,
            "head":{"ref":"topic","sha":"{{Head}}","repo":{"full_name":"Owner/Project"} },
            "base":{"ref":"main","repo":{"full_name":"owner/project"} } }]
            """;
        var adapter = new GitHubForge(static (_, arguments, _) => Task.FromResult(arguments[3] == "graphql" ? Response("ready") : listing));
        var listed = await adapter.ListAsync(_target, CancellationToken.None);
        var inspected = await adapter.ReadAsync(_target, ChangeId, CancellationToken.None);
        await Assert.That(listed[0]).IsEqualTo(inspected.Change);
    }

    /// <summary>Partial GraphQL data must never become an apparently healthy review.</summary>
    /// <returns>The error check.</returns>
    [Test]
    internal async Task RefusesGraphErrors()
    {
        var adapter = new GitHubForge(static (_, _, _) => Task.FromResult("{\"errors\":[{\"message\":\"denied\"}],\"data\":null}"));
        await Assert.That(() => adapter.ReadAsync(_target, ChangeId, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Merge requests carry the reviewed commit and never bypass server rules.</summary>
    /// <param name="merged">Whether the API reports a successful merge.</param>
    /// <returns>The conditional merge assertions.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task MergeRequiresServerConfirmation(bool merged)
    {
        string[] sent = [];
        var adapter = new GitHubForge((_, arguments, _) =>
        {
            sent = arguments;
            return Task.FromResult(merged ? "{\"merged\":true}" : "{\"merged\":false}");
        });
        var change = new ForgeChange(ChangeId, "Review", Topic, "main", "https://github.com/owner/project/pull/7", Head, false, false);
        var review = new ForgeReview(change, Basis, string.Empty, []);
        if (merged)
        {
            await adapter.MergeAsync(_target, review, "squash", CancellationToken.None);
        }
        else
        {
            await Assert.That(() => adapter.MergeAsync(_target, review, "squash", CancellationToken.None)).Throws<InvalidOperationException>();
        }

        await Assert.That(sent).Contains($"sha={Head}").And.Contains("merge_method=squash");
        await Assert.That(sent).Contains("commit_title=Review").And.Contains("commit_message=Merge pull request #7.");
        await Assert.That(sent).DoesNotContain("--admin").And.DoesNotContain("bypass_rules=true");
        await Assert.That(() => adapter.MergeAsync(_target, review with { Gate = "Blocked" }, "merge", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Publication stops before writing if the remote branch changed.</summary>
    /// <param name="same">Whether the source still matches the preview.</param>
    /// <returns>The publication checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task PublicationRequiresReviewedSource(bool same)
    {
        List<string[]> calls = [];
        var adapter = new GitHubForge((_, arguments, _) =>
        {
            calls.Add(arguments);
            var value = calls.Count == 1 ? $"{{\"object\":{{\"sha\":\"{(same ? Head : Basis)}\"}}}}" : "{\"html_url\":\"https://github.com/owner/project/pull/7\"}";
            return Task.FromResult(value);
        });
        if (same)
        {
            await Assert.That(await adapter.PublishAsync(_target, Topic, Head, "main", "Edited title", "Edited body", CancellationToken.None))
                .IsEqualTo("https://github.com/owner/project/pull/7");
            await Assert.That(calls[^1]).Contains("title=Edited title").And.Contains("body=Edited body");
        }
        else
        {
            await Assert.That(() => adapter.PublishAsync(_target, Topic, Head, "main", "Title", "Body", CancellationToken.None)).Throws<InvalidOperationException>();
            await Assert.That(calls).HasSingleItem();
        }
    }

    /// <summary>Retains fork identity and refuses an incomplete open change list.</summary>
    /// <param name="many">Whether a complete page repeats past the inspection bound.</param>
    /// <returns>The list inspection checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ListsForksAndRefusesTruncation(bool many)
    {
        const string item = """
            {"number":7,"title":"Fork change","html_url":"https://github.com/owner/project/pull/7","draft":false,
            "head":{"ref":"topic","sha":"source","repo":null},"base":{"ref":"main","repo":{"full_name":"owner/project"}}}
            """;
        const int pageSize = 100;
        var items = new List<string>();
        var count = many ? pageSize : 1;
        for (var index = 0; index < count; index++)
        {
            items.Add(item);
        }

        var json = $"[{string.Join(',', items)}]";
        var adapter = new GitHubForge((_, _, _) => Task.FromResult(json));
        if (many)
        {
            await Assert.That(() => adapter.ListAsync(_target, CancellationToken.None)).Throws<InvalidOperationException>();
            return;
        }

        var result = await adapter.ListAsync(_target, CancellationToken.None);
        await Assert.That(result).HasSingleItem();
        await Assert.That(result[0].Fork).IsTrue();
        await Assert.That(result[0].Branch).IsEqualTo(Topic);
    }

    /// <summary>Creates a bounded review fixture with one thread and one check.</summary>
    /// <param name="variant">The outstanding requirement.</param>
    /// <returns>The remote GraphQL response.</returns>
    private static string Response(string variant)
    {
        const string negative = "false";
        const string positive = "true";
        var state = variant == "blocked" ? "BLOCKED" : "CLEAN";
        var conclusion = variant switch { "failed" => "FAILURE", "pending" => string.Empty, _ => "SUCCESS" };
        var threads = variant == "pages" ? positive : negative;
        var comments = variant == "comments" ? positive : negative;
        var checks = variant == "checks" ? positive : negative;
        var resolved = variant == "thread" ? negative : positive;
        var decision = variant == "review" ? "REVIEW_REQUIRED" : "APPROVED";
        return $$"""
            {"data":{"repository":{"pullRequest":{
              "number":7,"title":"Review","headRefName":"topic","baseRefName":"main","url":"https://github.com/owner/project/pull/7",
              "headRefOid":"{{Head}}","baseRefOid":"{{Basis}}","isDraft":false,"isCrossRepository":false,"state":"OPEN",
              "mergeable":"MERGEABLE","mergeStateStatus":"{{state}}","reviewDecision":"{{decision}}","viewerCanUpdate":true,
              "reviewThreads":{"pageInfo":{"hasNextPage":{{threads}}},"nodes":[{"isResolved":{{resolved}},"isOutdated":false,"path":"test.cs","line":7,
                "comments":{"pageInfo":{"hasNextPage":{{comments}}},"nodes":[{"body":"Check the result","url":"https://github.com/comment","author":{"login":"reviewer"} }]} }]},
              "commits":{"nodes":[{"commit":{"statusCheckRollup":{"state":"SUCCESS","contexts":{"pageInfo":{"hasNextPage":{{checks}}},"nodes":[
                {"name":"Build","status":"IN_PROGRESS","conclusion":"{{conclusion}}","detailsUrl":"https://github.com/check","title":"Compiler result","summary":"Build output","text":"Details"}
              ]} } } }]}
            } } } }
            """;
    }
}
