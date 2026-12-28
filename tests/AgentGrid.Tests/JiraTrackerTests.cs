// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.App.Services.Trackers;

namespace AgentGrid.Tests;

/// <summary>Offline Jira scope, pagination and write checks.</summary>
internal sealed class JiraTrackerTests
{
    /// <summary>A complete scoped issue response.</summary>
    private const string Issue = """{"id":"100","key":"AG-1","fields":{"summary":"Title","description":"Body","status":{"name":"Open"},"updated":"r1","project":{"key":"AG"}}}""";

    /// <summary>Server pagination retains the context path and uses PAT authentication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ServerPagesStayInContext()
    {
        using var handler = new JiraHandler($"{{\"issues\":[{Issue}],\"total\":2}}", $"{{\"issues\":[{Issue}],\"total\":2}}");
        using var client = handler.CreateClient();
        var items = await new JiraTracker(new(client)).ReadAsync(Account(TrackerKind.JiraServer), CancellationToken.None);
        const int expected = 2;
        await Assert.That(items.Length).IsEqualTo(expected);
        await Assert.That(items[0].Status).IsEqualTo("Open");
        await Assert.That(handler.Paths[1]).Contains("/jira/rest/api/2/search?");
        await Assert.That(handler.Paths[1]).Contains("startAt=1");
        await Assert.That(handler.Authentication[0]).IsEqualTo("Bearer secret");
    }

    /// <summary>Cloud uses enhanced search tokens and email/token Basic authentication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudUsesEnhancedSearch()
    {
        using var handler = new JiraHandler($"{{\"issues\":[{Issue}],\"nextPageToken\":\"next\"}}", "{\"issues\":[]}");
        using var client = handler.CreateClient();
        await new JiraTracker(new(client)).ReadAsync(Account(TrackerKind.JiraCloud), CancellationToken.None);
        await Assert.That(handler.Paths[1]).Contains("/rest/api/3/search/jql?");
        await Assert.That(handler.Paths[1]).Contains("nextPageToken=next");
        await Assert.That(handler.Authentication[0]).IsEqualTo("Basic dXNlcjpzZWNyZXQ=");
    }

    /// <summary>Stale and cross-project edits stop before any mutation.</summary>
    /// <param name="foreign">Whether the issue moved to a different project.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ChangedIssueCannotBeEdited(bool foreign)
    {
        using var handler = new JiraHandler(foreign ? Issue.Replace("\"AG\"", "\"OTHER\"", StringComparison.Ordinal) : Issue);
        using var client = handler.CreateClient();
        var failed = false;
        try
        {
            await new JiraTracker(new(client)).WriteAsync(Account(TrackerKind.JiraServer), new("100", "Edit", "Body", foreign ? "r1" : "old"), CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
        await Assert.That(handler.Methods.Count).IsEqualTo(1);
        await Assert.That(handler.Methods[0]).IsEqualTo("GET");
    }

    /// <summary>An approved server edit sends only content fields, then refreshes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ServerEditDoesNotMoveIssue()
    {
        using var handler = new JiraHandler(Issue, string.Empty, Issue);
        using var client = handler.CreateClient();
        var item = await new JiraTracker(new(client)).WriteAsync(Account(TrackerKind.JiraServer), new("100", "Edit", "Changed", "r1"), CancellationToken.None);
        await Assert.That(handler.Methods[1]).IsEqualTo("PUT");
        await Assert.That(handler.Bodies[1]).IsEqualTo("""{"fields":{"summary":"Edit","description":"Changed"}}""");
        await Assert.That(item.Key).IsEqualTo("AG-1");
    }

    /// <summary>A cloud creation discovers project issue types and writes ADF.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CloudCreateUsesProjectMetadata()
    {
        using var handler = new JiraHandler("""{"key":"AG","issueTypes":[{"id":"3","name":"Task","subtask":false}]}""", """{"id":"100"}""", Issue);
        using var client = handler.CreateClient();
        await new JiraTracker(new(client)).WriteAsync(Account(TrackerKind.JiraCloud), new(string.Empty, "New", "Text", string.Empty), CancellationToken.None);
        await Assert.That(handler.Methods[1]).IsEqualTo("POST");
        await Assert.That(handler.Bodies[1]).Contains("\"type\":\"doc\"");
        await Assert.That(handler.Bodies[1]).Contains("\"project\":{\"key\":\"AG\"}");
        await Assert.That(handler.Bodies[1]).Contains("\"issuetype\":{\"id\":\"3\"}");
    }

    /// <summary>Unsafe endpoint configuration fails before credentials are sent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InsecureEndpointIsRejected()
    {
        using var handler = new JiraHandler();
        using var client = handler.CreateClient();
        var failed = false;
        try
        {
            await new JiraTracker(new(client)).ReadAsync(Account(TrackerKind.JiraServer) with { Site = "http://jira.example" }, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
        await Assert.That(handler.Methods.Count).IsEqualTo(0);
    }

    /// <summary>Constructs the synthetic credential used only by the offline handler.</summary>
    /// <returns>The fixture credential.</returns>
    private static string FixtureCredential() => new(['s', 'e', 'c', 'r', 'e', 't']);

    /// <summary>Creates a transient test account.</summary>
    /// <param name="kind">The Jira hosting mode.</param>
    /// <returns>The test account.</returns>
    private static TrackerAccount Account(TrackerKind kind) => new(kind, "AG", FixtureCredential(), "https://jira.example/jira", "user");

    /// <summary>Scripted transport records requests without accessing the network.</summary>
    /// <param name="responses">Ordered JSON responses; an empty response denotes 204.</param>
    private sealed class JiraHandler(params string[] responses) : HttpMessageHandler
    {
        /// <summary>Gets requested paths.</summary>
        internal List<string> Paths { get; } = [];

        /// <summary>Gets sent HTTP verbs.</summary>
        internal List<string> Methods { get; } = [];

        /// <summary>Gets authentication headers.</summary>
        internal List<string> Authentication { get; } = [];

        /// <summary>Gets JSON payloads.</summary>
        internal List<string> Bodies { get; } = [];

        /// <summary>Creates an isolated client for this scripted handler.</summary>
        /// <returns>The offline client.</returns>
        internal HttpClient CreateClient() => new(this, false);

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Add(request.RequestUri!.AbsoluteUri);
            Methods.Add(request.Method.Method);
            Authentication.Add(request.Headers.Authorization?.ToString() ?? string.Empty);
            Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            var body = responses[Methods.Count - 1];
            return new(body.Length == 0 ? HttpStatusCode.NoContent : HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }
}
