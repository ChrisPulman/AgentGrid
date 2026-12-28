// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Services.Trackers;

/// <summary>Project-scoped Jira Cloud and self-managed Jira REST adapter.</summary>
/// <param name="http">Bounded authenticated transport.</param>
internal sealed class JiraTracker(TrackerHttp http) : ITracker
{
    /// <summary>Fields needed for display, project validation and conflict checking.</summary>
    private const string FieldsName = "fields";

    /// <summary>Description property.</summary>
    private const string DescriptionName = "description";

    /// <summary>Document children property.</summary>
    private const string ContentName = "content";

    /// <summary>Maximum supported pages.</summary>
    private const int MaximumPages = 1000;

    /// <summary>Requested issue fields.</summary>
    private const string Fields = "summary,description,status,updated,project";

    /// <inheritdoc/>
    public async Task<TrackerItem[]> ReadAsync(TrackerAccount account, CancellationToken token)
    {
        Validate(account);
        var items = new List<TrackerItem>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        var cursor = string.Empty;
        var start = 0;
        for (var page = 0; page < MaximumPages; page++)
        {
            var cloud = account.Kind == TrackerKind.JiraCloud;
            var query = Query(account, cursor, start);
            using var request = Request(account, HttpMethod.Get, (cloud ? "search/jql?" : "search?") + query);
            var result = await http.ReadAsync(request, token);
            var issues = result.GetProperty("issues");
            foreach (var issue in issues.EnumerateArray())
            {
                CheckProject(account, issue);
                items.Add(Item(account, issue));
            }

            cursor = cloud ? NextCursor(result, cursors) : string.Empty;
            start += issues.GetArrayLength();
            var done = cloud ? cursor.Length == 0 : ServerDone(result, start, issues.GetArrayLength());
            if (done)
            {
                return [.. items];
            }
        }

        throw new InvalidOperationException("Jira exceeded the supported page limit.");
    }

    /// <inheritdoc/>
    public async Task<TrackerItem> WriteAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        Validate(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Title);
        var create = draft.Id.Length == 0;
        JsonElement original = default;
        var issueType = string.Empty;
        if (create)
        {
            issueType = await IssueTypeAsync(account, token);
        }
        else
        {
            original = await OriginalAsync(account, draft, token);
        }

        var bytes = Payload(account, draft, original, issueType);
        using var request = Request(account, create ? HttpMethod.Post : HttpMethod.Put, create ? "issue" : $"issue/{Uri.EscapeDataString(draft.Id)}");
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = new("application/json");
        var response = await http.ReadAsync(request, token);
        var id = create ? response.GetProperty("id").GetString() ?? throw new InvalidOperationException("Jira omitted the new issue ID.") : draft.Id;
        var updated = await GetAsync(account, id, token);
        CheckProject(account, updated);
        return Item(account, updated);
    }

    /// <summary>Creates a request without discarding a self-managed context path.</summary>
    /// <param name="account">The account.</param>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <returns>The result.</returns>
    private static HttpRequestMessage Request(TrackerAccount account, HttpMethod method, string path)
    {
        var version = account.Kind == TrackerKind.JiraCloud ? "3" : "2";
        var request = new HttpRequestMessage(method, $"{account.Site.TrimEnd('/')}/rest/api/{version}/{path}");
        request.Headers.Accept.Add(new("application/json"));
        request.Headers.Authorization = account.Kind == TrackerKind.JiraCloud
            ? new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{account.User}:{account.Secret}")))
            : new AuthenticationHeaderValue("Bearer", account.Secret);
        return request;
    }

    /// <summary>Rejects ambiguous scopes before sending credentials.</summary>
    /// <param name="account">The account.</param>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private static void Validate(TrackerAccount account)
    {
        if (account.Kind is not (TrackerKind.JiraCloud or TrackerKind.JiraServer) || !ValidSite(account.Site))
        {
            throw new InvalidOperationException("An explicit HTTPS Jira site is required.");
        }

        if (string.IsNullOrWhiteSpace(account.Target) || !ValidKey(account.Target))
        {
            throw new InvalidOperationException("A Jira project key is required.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(account.Secret);
        if (account.Kind == TrackerKind.JiraCloud)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(account.User);
        }
    }

    /// <summary>Confirms that a returned issue remains inside the selected project.</summary>
    /// <param name="account">The account.</param>
    /// <param name="issue">The issue.</param>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private static void CheckProject(TrackerAccount account, JsonElement issue)
    {
        if (!string.Equals(Text(issue.GetProperty(FieldsName).GetProperty("project"), "key"), account.Target, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The Jira issue does not belong to the selected project.");
        }
    }

    /// <summary>Maps a provider issue while constructing its trusted browse link.</summary>
    /// <param name="account">The account.</param>
    /// <param name="issue">The issue.</param>
    /// <returns>The result.</returns>
    private static TrackerItem Item(TrackerAccount account, JsonElement issue)
    {
        var fields = issue.GetProperty(FieldsName);
        var key = Text(issue, "key");
        return new(
            Text(issue, "id"),
            key,
            Text(fields, "summary"),
            Description(fields.GetProperty(DescriptionName)),
            Text(fields.GetProperty("status"), "name"),
            Text(fields, "updated"),
            $"{account.Site.TrimEnd('/')}/browse/{Uri.EscapeDataString(key)}");
    }

    /// <summary>Reads optional scalar text.</summary>
    /// <param name="value">The value.</param>
    /// <param name="name">The name.</param>
    /// <returns>The result.</returns>
    private static string Text(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() ?? string.Empty : string.Empty;

    /// <summary>Extracts readable text from Jira document nodes.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    private static string Description(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        if (Text(value, "type") == "hardBreak")
        {
            return "\n";
        }

        if (value.TryGetProperty(ContentName, out var children))
        {
            var separator = Text(value, "type") == "doc" ? "\n" : string.Empty;
            var text = new List<string>();
            foreach (var child in children.EnumerateArray())
            {
                text.Add(Description(child));
            }

            return string.Join(separator, text);
        }

        return Text(value, "text");
    }

    /// <summary>Writes plain editor text as an Atlassian document.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="body">The body.</param>
    private static void WriteDescription(Utf8JsonWriter writer, string body)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "doc");
        writer.WriteNumber("version", 1);
        writer.WriteStartArray(ContentName);
        foreach (var line in body.Split('\n'))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "paragraph");
            writer.WriteStartArray(ContentName);
            if (line.Length > 0)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", line);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Builds a bounded search query.</summary>
    /// <param name="account">The account.</param>
    /// <param name="cursor">The cursor.</param>
    /// <param name="start">The start.</param>
    /// <returns>The result.</returns>
    private static string Query(TrackerAccount account, string cursor, int start)
    {
        var jql = Uri.EscapeDataString($"project = \"{account.Target}\" ORDER BY key ASC");
        var query = $"jql={jql}&fields={Fields}&maxResults=100";
        if (account.Kind != TrackerKind.JiraCloud)
        {
            return $"{query}&startAt={start.ToString(CultureInfo.InvariantCulture)}";
        }

        return cursor.Length == 0 ? query : $"{query}&nextPageToken={Uri.EscapeDataString(cursor)}";
    }

    /// <summary>Validates a cloud continuation token.</summary>
    /// <param name="result">The search response.</param>
    /// <param name="cursors">The cursors.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private static string NextCursor(JsonElement result, HashSet<string> cursors)
    {
        var cursor = Text(result, "nextPageToken");
        if (cursor.Length > 0 && !cursors.Add(cursor))
        {
            throw new InvalidOperationException("Jira returned a repeated page token.");
        }

        return cursor;
    }

    /// <summary>Checks server page progress.</summary>
    /// <param name="result">The search response.</param>
    /// <param name="start">The start.</param>
    /// <param name="count">The count.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private static bool ServerDone(JsonElement result, int start, int count)
    {
        if (start >= result.GetProperty("total").GetInt32())
        {
            return true;
        }

        if (count == 0)
        {
            throw new InvalidOperationException("Jira pagination made no progress.");
        }

        return false;
    }

    /// <summary>Checks an endpoint before transmitting secrets.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
    private static bool ValidSite(string value) => Uri.TryCreate(value, UriKind.Absolute, out var site)
        && site.Scheme == Uri.UriSchemeHttps && site.UserInfo.Length == 0 && site.Query.Length == 0 && site.Fragment.Length == 0;

    /// <summary>Restricts project keys to unambiguous JQL identifiers.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The result.</returns>
    private static bool ValidKey(string key)
    {
        foreach (var character in key)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Encodes the exact content edit without adding project fields to an update.</summary>
    /// <param name="account">The account.</param>
    /// <param name="draft">The draft.</param>
    /// <param name="original">The original.</param>
    /// <param name="issueType">The issueType.</param>
    /// <returns>The result.</returns>
    private static byte[] Payload(TrackerAccount account, TrackerDraft draft, JsonElement original, string issueType)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject(FieldsName);
            writer.WriteString("summary", draft.Title);
            WriteBody(writer, account, draft, original);
            if (draft.Id.Length == 0)
            {
                writer.WriteStartObject("project");
                writer.WriteString("key", account.Target);
                writer.WriteEndObject();
                writer.WriteStartObject("issuetype");
                writer.WriteString("id", issueType);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    /// <summary>Preserves rich Jira documents when only the title changed.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="account">The account.</param>
    /// <param name="draft">The draft.</param>
    /// <param name="original">The original.</param>
    private static void WriteBody(Utf8JsonWriter writer, TrackerAccount account, TrackerDraft draft, JsonElement original)
    {
        writer.WritePropertyName(DescriptionName);
        if (draft.Id.Length > 0 && string.Equals(Description(original.GetProperty(FieldsName).GetProperty(DescriptionName)), draft.Body, StringComparison.Ordinal))
        {
            original.GetProperty(FieldsName).GetProperty(DescriptionName).WriteTo(writer);
        }
        else if (account.Kind == TrackerKind.JiraCloud)
        {
            WriteDescription(writer, draft.Body);
        }
        else
        {
            writer.WriteStringValue(draft.Body);
        }
    }

    /// <summary>Finds an allowed standard issue type in the selected project.</summary>
    /// <param name="account">The account.</param>
    /// <param name="token">The token.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private async Task<string> IssueTypeAsync(TrackerAccount account, CancellationToken token)
    {
        using var request = Request(account, HttpMethod.Get, $"project/{Uri.EscapeDataString(account.Target)}");
        var project = await http.ReadAsync(request, token);
        if (!string.Equals(Text(project, "key"), account.Target, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Jira resolved a different project.");
        }

        var issueType = string.Empty;
        foreach (var type in project.GetProperty("issueTypes").EnumerateArray())
        {
            if (type.TryGetProperty("subtask", out var subtask) && subtask.GetBoolean())
            {
                continue;
            }

            issueType = Text(type, "id");
            if (string.Equals(Text(type, "name"), "Task", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return issueType.Length > 0 ? issueType : throw new InvalidOperationException("The project has no available standard issue type.");
    }

    /// <summary>Rechecks identity, project and revision immediately before an edit.</summary>
    /// <param name="account">The account.</param>
    /// <param name="draft">The draft.</param>
    /// <param name="token">The token.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException">The scope or provider state is invalid.</exception>
    private async Task<JsonElement> OriginalAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(draft.Revision);
        var original = await GetAsync(account, draft.Id, token);
        CheckProject(account, original);
        if (!string.Equals(Text(original, "id"), draft.Id, StringComparison.Ordinal)
            || !string.Equals(Text(original.GetProperty(FieldsName), "updated"), draft.Revision, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The Jira issue changed. Refresh before editing.");
        }

        return original;
    }

    /// <summary>Fetches the latest issue before a mutation or after a successful write.</summary>
    /// <param name="account">The account.</param>
    /// <param name="id">The id.</param>
    /// <param name="token">The token.</param>
    /// <returns>The result.</returns>
    private async Task<JsonElement> GetAsync(TrackerAccount account, string id, CancellationToken token)
    {
        using var request = Request(account, HttpMethod.Get, $"issue/{Uri.EscapeDataString(id)}?fields={Fields}");
        return await http.ReadAsync(request, token);
    }
}
