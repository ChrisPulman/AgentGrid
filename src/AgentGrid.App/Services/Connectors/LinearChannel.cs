// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Polls approved Linear issue comments and replies in their original threads.</summary>
/// <param name="http">The bounded HTTP transport.</param>
internal sealed class LinearChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>The maximum supported comment pages.</summary>
    private const int MaximumPages = 10;

    /// <summary>The maximum supported comment text.</summary>
    private const int MaximumText = 32_000;

    /// <summary>The API endpoint.</summary>
    private const string Endpoint = "https://api.linear.app/graphql";

    /// <summary>The issue field name.</summary>
    private const string IssueField = "issue";

    /// <summary>The selected issue and paginated human comments.</summary>
    private const string Comments = "query AgentGridComments($issue: String!, $cursor: String) { issue(id: $issue) { id comments(first: 100, after: $cursor) { "
        + "nodes { id body botActor { type } user { id } issue { id } parent { id } } pageInfo { hasNextPage endCursor } } } }";

    /// <summary>The mutation for a reviewed reply to a root comment.</summary>
    private const string Reply = "mutation AgentGridReply($issue: String!, $parent: String!, $body: String!) { "
        + "commentCreate(input: {issueId: $issue, parentId: $parent, body: $body, doNotSubscribeToIssue: true}) { success } }";

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        RequireSource(source);
        List<ChannelPost> posts = [];
        string? cursor = null;
        for (var page = 0; page < MaximumPages; page++)
        {
            using var request = Request(source, Comments, cursor);
            var result = RequireResult(await http.ReadAsync(request, token).ConfigureAwait(false));
            var issue = result.GetProperty(IssueField);
            if (issue.ValueKind != JsonValueKind.Object || issue.GetProperty("id").GetString() != source.Target)
            {
                throw new InvalidOperationException("Linear did not return the approved issue.");
            }

            var comments = issue.GetProperty("comments");
            foreach (var comment in comments.GetProperty("nodes").EnumerateArray())
            {
                if (ReadPost(source, comment) is { } post)
                {
                    posts.Add(post);
                }
            }

            var pageInfo = comments.GetProperty("pageInfo");
            if (!pageInfo.GetProperty("hasNextPage").GetBoolean())
            {
                return [.. posts];
            }

            var next = pageInfo.GetProperty("endCursor").GetString();
            if (string.IsNullOrWhiteSpace(next) || next == cursor)
            {
                throw new InvalidOperationException("Linear returned an invalid comment cursor.");
            }

            cursor = next;
        }

        throw new InvalidOperationException("This Linear issue exceeds the supported comment scan. Choose a smaller issue.");
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        RequireSource(source);
        if (!IsId(post.ThreadId) || post.Sender != source.Sender || string.IsNullOrWhiteSpace(text) || text.Length > MaximumText)
        {
            throw new InvalidOperationException("The reviewed Linear reply must belong to an approved sender and comment thread.");
        }

        using var request = Request(source, Reply, null, post.ThreadId, text);
        var result = RequireResult(await http.ReadAsync(request, token).ConfigureAwait(false));
        if (!result.GetProperty("commentCreate").GetProperty("success").GetBoolean())
        {
            throw new InvalidOperationException("Linear did not confirm the reply. Check the issue before trying again.");
        }
    }

    /// <summary>Requires immutable issue and user UUIDs with a locally supplied credential.</summary>
    /// <param name="source">Approved scope.</param>
    /// <exception cref="InvalidOperationException">The scope is invalid.</exception>
    private static void RequireSource(ChannelSource source)
    {
        if (source.Kind != ChannelKind.Linear || !IsId(source.Target) || !IsId(source.Sender) || string.IsNullOrWhiteSpace(source.Credential))
        {
            throw new InvalidOperationException("Choose a Linear issue UUID and sender UUID using Copy model UUID.");
        }
    }

    /// <summary>Checks canonical UUID syntax.</summary>
    /// <param name="value">Identity returned by Linear.</param>
    /// <returns>Whether it is a nonempty UUID.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsId(string value) => Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty;

    /// <summary>Checks author, resource and bot attribution before exposing comment text.</summary>
    /// <param name="source">Approved resource and sender.</param>
    /// <param name="comment">API comment.</param>
    /// <returns>A human post from the approved issue or no entry.</returns>
    private static ChannelPost? ReadPost(ChannelSource source, JsonElement comment)
    {
        if (!IsApprovedComment(source, comment))
        {
            return null;
        }

        var commentId = comment.GetProperty("id").GetString() ?? string.Empty;
        var parent = comment.GetProperty("parent");
        var thread = parent.ValueKind == JsonValueKind.Null ? commentId : parent.GetProperty("id").GetString() ?? string.Empty;
        var text = comment.GetProperty("body").GetString();
        return IsId(commentId) && IsId(thread) && !string.IsNullOrWhiteSpace(text) && text.Length <= MaximumText
            ? new(commentId, thread, source.Sender, text)
            : null;
    }

    /// <summary>Checks that one human wrote on the approved issue.</summary>
    /// <param name="source">Approved issue and person.</param>
    /// <param name="comment">Returned comment.</param>
    /// <returns>Whether the attribution is approved.</returns>
    private static bool IsApprovedComment(ChannelSource source, JsonElement comment) =>
        comment.GetProperty("botActor").ValueKind == JsonValueKind.Null && comment.GetProperty("user") is { ValueKind: JsonValueKind.Object } user
        && user.GetProperty("id").GetString() == source.Sender && comment.GetProperty(IssueField) is { ValueKind: JsonValueKind.Object } issue
        && issue.GetProperty("id").GetString() == source.Target;

    /// <summary>Rejects partial GraphQL failures before processing any data.</summary>
    /// <param name="result">Response envelope.</param>
    /// <returns>The successful data object.</returns>
    /// <exception cref="InvalidOperationException">GraphQL returned errors or no data.</exception>
    private static JsonElement RequireResult(JsonElement result)
    {
        if ((result.TryGetProperty("errors", out var errors) && errors.ValueKind != JsonValueKind.Null)
            || !result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("Linear returned an API error. Check the credential and issue access.");
        }

        return data;
    }

    /// <summary>Serializes GraphQL variables without interpolating caller content into the query.</summary>
    /// <param name="source">Approved scope and credential.</param>
    /// <param name="query">Constant query.</param>
    /// <param name="cursor">Opaque pagination token.</param>
    /// <param name="parent">Root comment UUID for a reply.</param>
    /// <param name="body">Reviewed reply text.</param>
    /// <returns>The disposable request.</returns>
    private static HttpRequestMessage Request(ChannelSource source, string query, string? cursor, string? parent = null, string? body = null)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
        {
            writer.WriteStartObject();
            writer.WriteString("query", query);
            writer.WriteStartObject("variables");
            writer.WriteString(IssueField, source.Target);
            if (parent is null)
            {
                writer.WriteString("cursor", cursor);
            }
            else
            {
                writer.WriteString("parent", parent);
                writer.WriteString("body", body);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new ByteArrayContent(bytes.ToArray()) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("Authorization", source.Credential);
        return request;
    }
}
