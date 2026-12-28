// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Trackers;

/// <summary>Reads and changes issues within one Linear team.</summary>
/// <param name="http">The checked transport.</param>
internal sealed class LinearTracker(TrackerHttp http) : ITracker
{
    /// <summary>The fields retained by a board snapshot.</summary>
    private const string Fields = "id identifier title description updatedAt url state { name } team { id }";

    /// <inheritdoc/>
    public async Task<TrackerItem[]> ReadAsync(TrackerAccount account, CancellationToken token)
    {
        Validate(account);
        var items = new List<TrackerItem>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            const string query = $$"""
                query Board($team: String!, $after: String) {
                  team(id: $team) { id issues(first: 50, after: $after) {
                    nodes { {{Fields}} } pageInfo { hasNextPage endCursor }
                  } }
                }
                """;
            var root = await SendAsync(account, query, [("team", account.Target), ("after", cursor)], token).ConfigureAwait(false);
            var scope = root.GetProperty("data").GetProperty("team");
            CheckTeam(scope.GetProperty("id").GetString(), account.Target);
            var issues = scope.GetProperty("issues");
            foreach (var issue in issues.GetProperty("nodes").EnumerateArray())
            {
                CheckTeam(issue.GetProperty("team").GetProperty("id").GetString(), account.Target);
                items.Add(Map(issue));
            }

            var page = issues.GetProperty("pageInfo");
            if (!page.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }

            cursor = page.GetProperty("endCursor").GetString();
            if (string.IsNullOrEmpty(cursor) || !cursors.Add(cursor))
            {
                throw new InvalidOperationException("Linear returned an invalid pagination cursor.");
            }
        }
        while (true);

        return [.. items];
    }

    /// <inheritdoc/>
    public async Task<TrackerItem> WriteAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        Validate(account);
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Title);

        var create = string.IsNullOrEmpty(draft.Id);
        if (!create)
        {
            const string check = $$"""query Current($id: String!) { issue(id: $id) { {{Fields}} } }""";
            var snapshot = await SendAsync(account, check, [("id", draft.Id)], token).ConfigureAwait(false);
            var current = snapshot.GetProperty("data").GetProperty("issue");
            CheckTeam(current.GetProperty("team").GetProperty("id").GetString(), account.Target);
            if (!string.Equals(current.GetProperty("id").GetString(), draft.Id, StringComparison.Ordinal)
                || string.IsNullOrEmpty(draft.Revision)
                || !string.Equals(current.GetProperty("updatedAt").GetString(), draft.Revision, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The Linear issue changed. Refresh it before editing.");
            }
        }

        var query = create
            ? $$"""
              mutation Create($team: String!, $title: String!, $body: String!) {
                issueCreate(input: { teamId: $team, title: $title, description: $body }) { success issue { {{Fields}} } }
              }
              """
            : $$"""
              mutation Edit($id: String!, $title: String!, $body: String!) {
                issueUpdate(id: $id, input: { title: $title, description: $body }) { success issue { {{Fields}} } }
              }
              """;
        var response = await SendAsync(account, query, [(create ? "team" : "id", create ? account.Target : draft.Id), ("title", draft.Title), ("body", draft.Body)], token).ConfigureAwait(false);
        var result = response.GetProperty("data").GetProperty(create ? "issueCreate" : "issueUpdate");
        if (!result.GetProperty("success").GetBoolean())
        {
            throw new InvalidOperationException("Linear did not accept the issue change.");
        }

        var updated = result.GetProperty("issue");
        CheckTeam(updated.GetProperty("team").GetProperty("id").GetString(), account.Target);
        return Map(updated);
    }

    /// <summary>Validates the configured team and credential before sending a request.</summary>
    /// <param name="account">The configured account.</param>
    /// <exception cref="ArgumentException">The account is incomplete or has the wrong service type.</exception>
    private static void Validate(TrackerAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (account.Kind != TrackerKind.Linear || !Guid.TryParse(account.Target, out _) || string.IsNullOrWhiteSpace(account.Secret))
        {
            throw new ArgumentException("A Linear team UUID and API key are required.", nameof(account));
        }
    }

    /// <summary>Rejects issues outside the configured team.</summary>
    /// <param name="actual">The issue's team UUID.</param>
    /// <param name="expected">The configured team UUID.</param>
    /// <exception cref="InvalidOperationException">The issue belongs to another team.</exception>
    private static void CheckTeam(string? actual, string expected)
    {
        if (!Guid.TryParse(actual, out var team) || team != Guid.Parse(expected))
        {
            throw new InvalidOperationException("The issue is outside the configured Linear team.");
        }
    }

    /// <summary>Maps a Linear issue without interpreting its Markdown.</summary>
    /// <param name="issue">The returned issue.</param>
    /// <returns>The board item.</returns>
    private static TrackerItem Map(JsonElement issue) => new(
        issue.GetProperty("id").GetString() ?? string.Empty,
        issue.GetProperty("identifier").GetString() ?? string.Empty,
        issue.GetProperty("title").GetString() ?? string.Empty,
        issue.GetProperty("description").GetString() ?? string.Empty,
        issue.GetProperty("state").GetProperty("name").GetString() ?? string.Empty,
        issue.GetProperty("updatedAt").GetString() ?? string.Empty,
        issue.GetProperty("url").GetString() ?? string.Empty);

    /// <summary>Sends an AOT-safe GraphQL request using variables for all external values.</summary>
    /// <param name="account">The transient credential.</param>
    /// <param name="query">The GraphQL document.</param>
    /// <param name="variables">The external values.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The service response.</returns>
    private async Task<JsonElement> SendAsync(TrackerAccount account, string query, (string Name, string? Value)[] variables, CancellationToken token)
    {
        await using var buffer = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("query", query);
            writer.WriteStartObject("variables");
            foreach (var (name, value) in variables)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.linear.app/graphql");
        request.Headers.Add("Authorization", account.Secret);
        request.Content = new ByteArrayContent(buffer.ToArray());
        request.Content.Headers.ContentType = new("application/json");
        return await http.ReadAsync(request, token).ConfigureAwait(false);
    }
}
