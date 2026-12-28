// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;

namespace AgentGrid.App.Services.Trackers;

/// <summary>Reads Projects v2 and edits only repository issues on the selected board.</summary>
/// <param name="http">The bounded transport.</param>
internal sealed class GitHubTracker(TrackerHttp http) : ITracker
{
    /// <summary>The issue fields used for both snapshots and mutation responses.</summary>
    private const string IssueFields = "id number title body updatedAt url repository { nameWithOwner }";

    /// <summary>The title JSON field.</summary>
    private const string TitleField = "title";

    /// <summary>The issue JSON field.</summary>
    private const string IssueField = "issue";

    /// <summary>Serializes writes, including the create and attach pair.</summary>
    private readonly Lock _writes = new();

    /// <summary>Prevents repeated creates after an uncertain response or partial success.</summary>
    private readonly HashSet<string> _attempts = [with(StringComparer.Ordinal)];

    /// <summary>Whether a write is awaiting the service.</summary>
    private bool _writing;

    /// <inheritdoc/>
    public async Task<TrackerItem[]> ReadAsync(TrackerAccount account, CancellationToken token)
    {
        var target = Parse(account.Target);
        var snapshots = new List<TrackerItem>();
        string? cursor = null;
        var cursors = (HashSet<string>)[with(StringComparer.Ordinal)];
        do
        {
            var query = $$$$$$$"""
                query($owner:String!,$cursor:String){
                  {{{{{{{target.Kind}}}}}}}(login:$owner){projectV2(number:{{{{{{{target.Number}}}}}}}){id
                    items(first:100,after:$cursor){nodes{id
                      fieldValueByName(name:"Status"){... on ProjectV2ItemFieldSingleSelectValue{name}}
                      content{__typename ... on Issue{ {{{{{{{IssueFields}}}}}}} }}}
                      pageInfo{hasNextPage endCursor}}}}}
                """;
            var result = await SendAsync(account, query, [("owner", target.Owner), ("cursor", cursor)], token);
            var project = result.GetProperty("data").GetProperty(target.Kind).GetProperty("projectV2");
            var connection = project.GetProperty("items");
            AddPage(connection, target.Repository, snapshots);

            var page = connection.GetProperty("pageInfo");
            cursor = page.GetProperty("hasNextPage").GetBoolean() ? Text(page, "endCursor") : null;
            if (cursor is not null && (cursor.Length == 0 || !cursors.Add(cursor)))
            {
                throw new InvalidOperationException("GitHub returned an invalid project cursor.");
            }
        }
        while (cursor is not null);
        return [.. snapshots];
    }

    /// <inheritdoc/>
    public async Task<TrackerItem> WriteAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        _ = Parse(account.Target);
        token.ThrowIfCancellationRequested();
        lock (_writes)
        {
            if (_writing)
            {
                throw new InvalidOperationException("Wait for the current GitHub write before submitting another.");
            }

            _writing = true;
        }

        try
        {
            return await WriteCoreAsync(account, draft, token);
        }
        finally
        {
            lock (_writes)
            {
                _writing = false;
            }
        }
    }

    /// <summary>Maps an issue without trusting a remote URL for requests.</summary>
    /// <param name="issue">The issue.</param>
    /// <param name="status">Its board status.</param>
    /// <returns>The editable snapshot.</returns>
    private static TrackerItem Item(JsonElement issue, string status) => new(
        Text(issue, "id"),
        $"#{issue.GetProperty("number").GetInt32().ToString(CultureInfo.InvariantCulture)}",
        Text(issue, TitleField),
        Text(issue, "body"),
        status,
        Text(issue, "updatedAt"),
        Text(issue, "url"));

    /// <summary>Reads a nullable string.</summary>
    /// <param name="value">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The value.</returns>
    private static string Text(JsonElement value, string name) => value.GetProperty(name).GetString() ?? string.Empty;

    /// <summary>Validates organization:owner/repository:number or user:owner/repository:number.</summary>
    /// <param name="value">The local target.</param>
    /// <returns>The validated components.</returns>
    /// <exception cref="ArgumentException">The target is malformed.</exception>
    private static (string Kind, string Owner, string Repo, string Repository, string Number) Parse(string value)
    {
        var parts = value.Split(':');
        if (parts.Length != 3 || (parts[0] != "organization" && parts[0] != "user")
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            throw new ArgumentException("Use organization:owner/repository:projectNumber or user:owner/repository:projectNumber.", nameof(value));
        }

        var repo = parts[1].Split('/');
        if (repo.Length != 2 || Array.Exists(repo, InvalidSegment))
        {
            throw new ArgumentException("Specify a valid GitHub owner/repository.", nameof(value));
        }

        return (parts[0], repo[0], repo[1], parts[1], number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Checks one owner or repository component.</summary>
    /// <param name="part">The component.</param>
    /// <returns>Whether it contains an invalid character.</returns>
    private static bool InvalidSegment(string part)
    {
        if (part.Length == 0)
        {
            return true;
        }

        foreach (var character in part)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_' and not '.')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Adds editable repository issues from one page.</summary>
    /// <param name="connection">The page.</param>
    /// <param name="repositoryName">The configured repository.</param>
    /// <param name="snapshots">The collected snapshots.</param>
    private static void AddPage(JsonElement connection, string repositoryName, List<TrackerItem> snapshots)
    {
        foreach (var node in connection.GetProperty("nodes").EnumerateArray())
        {
            var content = node.GetProperty("content");
            if (content.ValueKind != JsonValueKind.Object || Text(content, "__typename") != "Issue")
            {
                continue;
            }

            if (!string.Equals(Text(content.GetProperty("repository"), "nameWithOwner"), repositoryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var status = node.GetProperty("fieldValueByName");
            snapshots.Add(Item(content, status.ValueKind == JsonValueKind.Object ? Text(status, "name") : string.Empty));
        }
    }

    /// <summary>Changes a revalidated issue or creates and attaches a repository issue.</summary>
    /// <param name="account">The configured account.</param>
    /// <param name="draft">The approved text.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The saved issue.</returns>
    /// <exception cref="InvalidOperationException">The create was already attempted or attachment was not confirmed.</exception>
    private async Task<TrackerItem> WriteCoreAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        var target = Parse(account.Target);
        if (draft.Id.Length != 0)
        {
            return await EditAsync(account, draft, token);
        }

        var find = $$$$$$$"""
            query($owner:String!,$repo:String!){repository(owner:$owner,name:$repo){id}
              {{{{{{{target.Kind}}}}}}}(login:$owner){projectV2(number:{{{{{{{target.Number}}}}}}}){id}}}
            """;
        var lookup = await SendAsync(account, find, [("owner", target.Owner), ("repo", target.Repo)], token);
        var payload = lookup.GetProperty("data");
        var repository = Text(payload.GetProperty("repository"), "id");
        var project = Text(payload.GetProperty(target.Kind).GetProperty("projectV2"), "id");
        var attempt = $"{TrackerStore.Digest(account.Secret)}{TrackerStore.Digest(account.Target)}{TrackerStore.Digest(draft.Title)}{TrackerStore.Digest(draft.Body)}";
        if (!_attempts.Add(attempt))
        {
            throw new InvalidOperationException("This create was already attempted. Check the repository and project before creating again; the issue may exist without project membership.");
        }

        const string Create = $$$$$$$"""
            mutation($id:ID!,$title:String!,$body:String!){
              createIssue(input:{repositoryId:$id,title:$title,body:$body}){issue{ {{{{{{{IssueFields}}}}}}} }}}
            """;
        JsonElement created;
        try
        {
            created = await SendAsync(account, Create, [("id", repository), (TitleField, draft.Title), ("body", draft.Body)], token);
        }
        catch (TrackerLimitException)
        {
            _ = _attempts.Remove(attempt);
            throw;
        }

        var issue = Item(created.GetProperty("data").GetProperty("createIssue").GetProperty(IssueField), string.Empty);
        try
        {
            const string Attach = "mutation($project:ID!,$issue:ID!){addProjectV2ItemById(input:{projectId:$project,contentId:$issue}){item{id}}}";
            _ = await SendAsync(account, Attach, [("project", project), (IssueField, issue.Id)], token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidOperationException(
                $"Issue {issue.Key} was created, but project attachment was not confirmed. Open {issue.Url} and check membership; do not create it again.",
                exception);
        }

        return issue;
    }

    /// <summary>Checks board membership and revision immediately before editing an issue.</summary>
    /// <param name="account">The configured account.</param>
    /// <param name="draft">The approved text.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The saved issue.</returns>
    /// <exception cref="InvalidOperationException">Membership or the revision changed remotely.</exception>
    private async Task<TrackerItem> EditAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        var board = await ReadAsync(account, token);
        var current = Array.Find(board, item => item.Id == draft.Id)
            ?? throw new InvalidOperationException("The issue is no longer on the selected repository project. Refresh before editing.");
        if (current.Revision != draft.Revision)
        {
            throw new InvalidOperationException("The issue changed remotely. Refresh before editing.");
        }

        const string Update = $$$$$$$"""
            mutation($id:ID!,$title:String!,$body:String!){
              updateIssue(input:{id:$id,title:$title,body:$body}){issue{ {{{{{{{IssueFields}}}}}}} }}}
            """;
        var updated = await SendAsync(account, Update, [("id", current.Id), (TitleField, draft.Title), ("body", draft.Body)], token);
        return Item(updated.GetProperty("data").GetProperty("updateIssue").GetProperty(IssueField), current.Status);
    }

    /// <summary>Sends one GraphQL operation without reflection-based serialization.</summary>
    /// <param name="account">The local credential.</param>
    /// <param name="query">The operation.</param>
    /// <param name="variables">Its string variables.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>The response.</returns>
    private async Task<JsonElement> SendAsync(TrackerAccount account, string query, (string Name, string? Value)[] variables, CancellationToken token)
    {
        await using var stream = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("query", query);
            writer.WriteStartObject("variables");
            foreach (var variable in variables)
            {
                writer.WriteString(variable.Name, variable.Value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/graphql");
        request.Headers.Authorization = new("Bearer", account.Secret);
        request.Headers.UserAgent.ParseAdd("AgentGrid/1.0");
        request.Content = new ByteArrayContent(stream.ToArray());
        request.Content.Headers.ContentType = new("application/json");
        return await http.ReadAsync(request, token);
    }
}
