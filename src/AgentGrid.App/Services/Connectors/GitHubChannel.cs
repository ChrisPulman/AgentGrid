// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads an approved GitHub issue and sends reviewed comments to that issue.</summary>
/// <param name="http">The bounded HTTP transport.</param>
internal sealed class GitHubChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>The largest supported page count.</summary>
    private const int MaximumPages = 10;

    /// <summary>The API page size.</summary>
    private const int PageSize = 100;

    /// <summary>The largest supported comment.</summary>
    private const int MaximumText = 32_000;

    /// <summary>The GitHub API origin.</summary>
    private const string Origin = "https://api.github.com";

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        var issue = RequireSource(source);
        List<ChannelPost> posts = [];
        for (var page = 1; page <= MaximumPages; page++)
        {
            using var request = Request(source, HttpMethod.Get, $"{issue}/comments?per_page={PageSize}&page={page}");
            var body = await http.ReadAsync(request, token).ConfigureAwait(false);
            if (body.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException("GitHub returned an invalid issue comment list.");
            }

            foreach (var comment in body.EnumerateArray())
            {
                if (ReadPost(source, issue, comment) is { } post)
                {
                    posts.Add(post);
                }
            }

            if (body.GetArrayLength() < PageSize)
            {
                return [.. posts];
            }
        }

        throw new InvalidOperationException("This issue exceeds the supported comment scan. Choose a smaller issue.");
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        var issue = RequireSource(source);
        if (post.ThreadId != source.Target || post.Sender != source.Sender || string.IsNullOrWhiteSpace(text) || text.Length > MaximumText)
        {
            throw new InvalidOperationException("The reviewed GitHub reply must belong to the approved issue and sender.");
        }

        using var request = Request(source, HttpMethod.Post, $"{issue}/comments");
        await using var content = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(content))
        {
            writer.WriteStartObject();
            writer.WriteString("body", text);
            writer.WriteEndObject();
        }

        request.Content = new ByteArrayContent(content.ToArray());
        request.Content.Headers.ContentType = new("application/json");
        await http.SendAsync(request, token).ConfigureAwait(false);
    }

    /// <summary>Requires a single repository issue and immutable numeric sender identity.</summary>
    /// <param name="source">Locally approved scope.</param>
    /// <returns>The fixed issue API URL.</returns>
    /// <exception cref="InvalidOperationException">The issue scope is invalid.</exception>
    private static string RequireSource(ChannelSource source)
    {
        var pieces = source.Target.Split(['/', '#']);
        if (source.Kind != ChannelKind.GitHub || pieces.Length != 3 || !SafeName(pieces[0]) || !SafeName(pieces[1])
            || !PositiveNumber(pieces[2]) || !PositiveNumber(source.Sender) || string.IsNullOrWhiteSpace(source.Credential))
        {
            throw new InvalidOperationException("Choose a GitHub issue as owner/repository#number and a numeric user ID.");
        }

        return $"{Origin}/repos/{pieces[0]}/{pieces[1]}/issues/{pieces[2]}";
    }

    /// <summary>Checks path components without allowing URL syntax.</summary>
    /// <param name="name">Owner or repository.</param>
    /// <returns>Whether this is a literal path segment.</returns>
    private static bool SafeName(string name)
    {
        if (name.Length == 0 || name is "." or "..")
        {
            return false;
        }

        foreach (var letter in name)
        {
            if (!char.IsAsciiLetterOrDigit(letter) && letter is not '-' and not '_' and not '.')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks GitHub's numeric issue and user identities.</summary>
    /// <param name="text">Decimal identity.</param>
    /// <returns>Whether the identity is positive and canonical.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PositiveNumber(string text) => ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && id != 0 && id.ToString(CultureInfo.InvariantCulture) == text;

    /// <summary>Rejects comments from another issue, bot or sender.</summary>
    /// <param name="source">Approved source.</param>
    /// <param name="issue">Exact API issue identity.</param>
    /// <param name="comment">API comment.</param>
    /// <returns>The accepted post or no entry.</returns>
    private static ChannelPost? ReadPost(ChannelSource source, string issue, JsonElement comment)
    {
        if (comment.GetProperty("issue_url").GetString() != issue || !comment.TryGetProperty("user", out var user)
            || user.ValueKind != JsonValueKind.Object || user.GetProperty("type").GetString() != "User"
            || user.GetProperty("id").GetRawText() != source.Sender)
        {
            return null;
        }

        var id = comment.GetProperty("id").GetRawText();
        var text = comment.GetProperty("body").GetString();
        return PositiveNumber(id) && !string.IsNullOrWhiteSpace(text) && text.Length <= MaximumText
            ? new(id, source.Target, source.Sender, text)
            : null;
    }

    /// <summary>Creates a request with credentials scoped to the fixed API origin.</summary>
    /// <param name="source">Approved credential.</param>
    /// <param name="method">HTTP verb.</param>
    /// <param name="address">Fixed-origin URL.</param>
    /// <returns>The disposable request.</returns>
    private static HttpRequestMessage Request(ChannelSource source, HttpMethod method, string address)
    {
        var request = new HttpRequestMessage(method, address);
        request.Headers.Authorization = new("Bearer", source.Credential);
        request.Headers.Accept.Add(new("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd("AgentGrid/1.0");
        request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
        return request;
    }
}
