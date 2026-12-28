// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.App.Services.Trackers;

namespace AgentGrid.Tests;

/// <summary>Checks Linear pagination, request scopes and guarded mutations without network access.</summary>
internal sealed class LinearTrackerTests
{
    /// <summary>Length of the temporary test credential.</summary>
    private const int SecretLength = 32;

    /// <summary>The expected request count across a page or preflight boundary.</summary>
    private const int TwoRequests = 2;

    /// <summary>The GraphQL variables property.</summary>
    private const string Variables = "variables";

    /// <summary>The configured team.</summary>
    private const string Team = "74bf8546-91d5-48e3-91bf-ea82d29fa2e1";

    /// <summary>The issue model identity.</summary>
    private const string Issue = "184e9da8-d93b-40db-94dc-077fcf43b444";

    /// <summary>The team account.</summary>
    private static readonly TrackerAccount _account = new(TrackerKind.Linear, Team, RandomNumberGenerator.GetHexString(SecretLength), string.Empty, string.Empty);

    /// <summary>Follows a team cursor and maps workflow state and nullable Markdown.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReadsAllTeamPages()
    {
        using var handler = new LinearHandler(Page(true, "next"), Page(false, null));
        using var client = handler.CreateClient();
        var items = await new LinearTracker(new TrackerHttp(client)).ReadAsync(_account, CancellationToken.None);
        await Assert.That(items.Length).IsEqualTo(TwoRequests);
        await Assert.That(items[0].Status).IsEqualTo("In Progress");
        await Assert.That(items[0].Body).IsEqualTo(string.Empty);
        await Assert.That(handler.Bodies.Count).IsEqualTo(TwoRequests);
        using var body = JsonDocument.Parse(handler.Bodies[1]);
        await Assert.That(body.RootElement.GetProperty(Variables).GetProperty("after").GetString()).IsEqualTo("next");
        await Assert.That(handler.Authorization).IsEqualTo(_account.Secret);
        await Assert.That(handler.Address).IsEqualTo("https://api.linear.app/graphql");
    }

    /// <summary>Prevents an endless loop when a service repeats its cursor.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsRepeatedCursor()
    {
        using var handler = new LinearHandler(Page(true, "next"), Page(true, "next"));
        using var client = handler.CreateClient();
        var tracker = new LinearTracker(new TrackerHttp(client));
        await Assert.That(() => tracker.ReadAsync(_account, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Bodies.Count).IsEqualTo(TwoRequests);
    }

    /// <summary>A changed revision prevents the mutation from being sent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsStaleRevision()
    {
        using var handler = new LinearHandler(Current(Team));
        using var client = handler.CreateClient();
        var tracker = new LinearTracker(new TrackerHttp(client));
        await Assert.That(() => tracker.WriteAsync(_account, new(Issue, "New", "Body", "old"), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Bodies.Count).IsEqualTo(1);
    }

    /// <summary>An issue moved to another team cannot be changed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsMovedIssue()
    {
        using var handler = new LinearHandler(Current("cb9c6ffc-ef64-4502-b973-740510c29068"));
        using var client = handler.CreateClient();
        var tracker = new LinearTracker(new TrackerHttp(client));
        await Assert.That(() => tracker.WriteAsync(_account, new(Issue, "New", "Body", "current"), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(handler.Bodies.Count).IsEqualTo(1);
    }

    /// <summary>Editing rechecks the issue, then sends only its title and Markdown.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UpdatesCheckedIssue()
    {
        using var handler = new LinearHandler(Current(Team), Mutation("issueUpdate"));
        using var client = handler.CreateClient();
        var result = await new LinearTracker(new TrackerHttp(client)).WriteAsync(_account, new(Issue, "Quoted \"title\"", "Body", "current"), CancellationToken.None);
        await Assert.That(result.Id).IsEqualTo(Issue);
        await Assert.That(handler.Bodies.Count).IsEqualTo(TwoRequests);
        using var body = JsonDocument.Parse(handler.Bodies[1]);
        await Assert.That(body.RootElement.GetProperty(Variables).GetProperty("title").GetString()).IsEqualTo("Quoted \"title\"");
        await Assert.That(body.RootElement.GetProperty(Variables).GetProperty("id").GetString()).IsEqualTo(Issue);
    }

    /// <summary>New issues are explicitly assigned to the configured team.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CreatesInConfiguredTeam()
    {
        using var handler = new LinearHandler(Mutation("issueCreate"));
        using var client = handler.CreateClient();
        _ = await new LinearTracker(new TrackerHttp(client)).WriteAsync(_account, new(string.Empty, "New", "Body", string.Empty), CancellationToken.None);
        using var body = JsonDocument.Parse(handler.Bodies[0]);
        await Assert.That(body.RootElement.GetProperty(Variables).GetProperty("team").GetString()).IsEqualTo(Team);
    }

    /// <summary>Builds a team page.</summary>
    /// <param name="more">Whether another page exists.</param>
    /// <param name="cursor">The next page cursor.</param>
    /// <returns>The GraphQL response.</returns>
    private static string Page(bool more, string? cursor) => $$"""
        {
          "data": {
            "team": {
              "id": "{{Team}}",
              "issues": {
                "nodes": [{{Model(Team)}}],
                "pageInfo": { "hasNextPage": {{(more ? "true" : "false")}}, "endCursor": {{(cursor is null ? "null" : $"\"{cursor}\"")}} }
              }
            }
          }
        }
        """;

    /// <summary>Builds an issue lookup response.</summary>
    /// <param name="team">The issue team.</param>
    /// <returns>The GraphQL response.</returns>
    private static string Current(string team) => $$$"""{"data":{"issue":{{{Model(team)}}}}}""";

    /// <summary>Builds a successful mutation response.</summary>
    /// <param name="operation">The mutation response property.</param>
    /// <returns>The GraphQL response.</returns>
    private static string Mutation(string operation) => $$$$"""{"data":{"{{{{operation}}}}":{"success":true,"issue":{{{{Model(Team)}}}}}}}""";

    /// <summary>Builds an issue with a selected team identity.</summary>
    /// <param name="team">The issue team.</param>
    /// <returns>The issue JSON.</returns>
    private static string Model(string team) => $$$"""
        {"id":"{{{Issue}}}","identifier":"TEAM-1","title":"Title","description":null,"updatedAt":"current",
        "url":"https://linear.app/test/issue/TEAM-1","state":{"name":"In Progress"},"team":{"id":"{{{team}}}"}}
        """;

    /// <summary>Supplies deterministic responses and records outbound request data.</summary>
    /// <param name="responses">The ordered service responses.</param>
    private sealed class LinearHandler(params string[] responses) : HttpMessageHandler
    {
        /// <summary>Gets the captured GraphQL payloads.</summary>
        internal List<string> Bodies { get; } = [];

        /// <summary>Gets the credential header.</summary>
        internal string Authorization { get; private set; } = string.Empty;

        /// <summary>Gets the request address.</summary>
        internal string Address { get; private set; } = string.Empty;

        /// <summary>Creates an isolated client for this in-memory response sequence.</summary>
        /// <returns>The test transport.</returns>
        internal HttpClient CreateClient() => new(this, false);

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = string.Concat(request.Headers.GetValues(nameof(Authorization)));
            Address = request.RequestUri?.AbsoluteUri ?? string.Empty;
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            return new(HttpStatusCode.OK) { Content = new StringContent(responses[Bodies.Count - 1], Encoding.UTF8, "application/json") };
        }
    }
}
