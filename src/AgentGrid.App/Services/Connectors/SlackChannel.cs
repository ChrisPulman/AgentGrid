// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads an approved Slack channel and posts reviewed replies to its original threads.</summary>
/// <param name="http">The bounded HTTP transport.</param>
internal sealed class SlackChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>The maximum entries requested from each Slack endpoint.</summary>
    private const int PageSize = 15;

    /// <summary>The maximum reviewed reply length.</summary>
    private const int MaximumReply = 4000;

    /// <summary>The Slack message timestamp field.</summary>
    private const string Timestamp = "ts";

    /// <summary>The Slack thread timestamp field.</summary>
    private const string ThreadTimestamp = "thread_ts";

    /// <summary>The permitted Slack identifier characters.</summary>
    private static readonly System.Buffers.SearchValues<char> _identity = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789");

    /// <summary>The next recent thread to inspect for each channel.</summary>
    private readonly Dictionary<string, int> _threads = [with(StringComparer.Ordinal)];

    /// <summary>The last fetched reply in each approved sender's thread.</summary>
    private readonly Dictionary<string, string> _replies = [with(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        RequireSource(source);
        using var request = Request(source, HttpMethod.Get, $"conversations.history?channel={source.Target}&limit={PageSize}");
        var response = await http.ReadAsync(request, token).ConfigureAwait(false);
        var messages = Messages(response);
        List<ChannelPost> posts = [];
        List<string> threads = [];
        foreach (var message in messages.EnumerateArray())
        {
            Add(source, message, posts);
            if (message.TryGetProperty("reply_count", out var count) && count.TryGetInt32(out var replies) && replies > 0 && IsTimestamp(Text(message, Timestamp)))
            {
                threads.Add(Text(message, Timestamp));
            }
        }

        if (threads.Count > 0)
        {
            var thread = NextThread(source.Target, threads);
            var key = $"{source.Target}/{source.Sender}/{thread}";
            using var replies = Request(source, HttpMethod.Get, $"conversations.replies?channel={source.Target}&ts={thread}&limit={PageSize}{Oldest(key)}");
            var page = Messages(await http.ReadAsync(replies, token).ConfigureAwait(false));
            foreach (var message in page.EnumerateArray())
            {
                Add(source, message, posts);
            }

            Advance(key, page);
        }

        return [.. posts];
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        RequireSource(source);
        if (post.Sender != source.Sender || !IsTimestamp(post.ThreadId) || !IsTimestamp(post.EventId)
            || string.IsNullOrWhiteSpace(text) || text.Length > MaximumReply)
        {
            throw new InvalidOperationException("Choose a reviewed Slack message and a reply of up to 4000 characters.");
        }

        using var request = Request(source, HttpMethod.Post, "chat.postMessage");
        request.Content = Content(source.Target, post.ThreadId, text);
        var response = await http.ReadAsync(request, token).ConfigureAwait(false);
        RequireSuccess(response);
    }

    /// <summary>Builds a fixed-origin authenticated Slack call.</summary>
    /// <param name="source">The approved channel.</param>
    /// <param name="method">The HTTP operation.</param>
    /// <param name="path">The validated endpoint suffix.</param>
    /// <returns>The disposable request.</returns>
    private static HttpRequestMessage Request(ChannelSource source, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, new Uri($"https://slack.com/api/{path}"));
        request.Headers.Authorization = new("Bearer", source.Credential);
        return request;
    }

    /// <summary>Requires a channel and human user identity with no URL syntax.</summary>
    /// <param name="source">The approved source.</param>
    /// <exception cref="InvalidOperationException">The identity is invalid.</exception>
    private static void RequireSource(ChannelSource source)
    {
        if (source.Kind != ChannelKind.Slack || !IsIdentity(source.Target, "CGD") || !IsIdentity(source.Sender, "UW") || string.IsNullOrWhiteSpace(source.Credential))
        {
            throw new InvalidOperationException("Choose a Slack channel ID, human user ID and credential.");
        }
    }

    /// <summary>Checks Slack identifier syntax before using it in a URL.</summary>
    /// <param name="value">The identifier.</param>
    /// <param name="prefixes">Permitted identifier kinds.</param>
    /// <returns>Whether it is an unambiguous identifier.</returns>
    private static bool IsIdentity(string value, string prefixes)
    {
        const int maximum = 80;
        return value.Length is > 1 and <= maximum && prefixes.Contains(value[0]) && value.AsSpan().IndexOfAnyExcept(_identity) < 0;
    }

    /// <summary>Checks a message timestamp without treating it as a floating-point number.</summary>
    /// <param name="value">The timestamp.</param>
    /// <returns>Whether it has Slack timestamp syntax.</returns>
    private static bool IsTimestamp(string value)
    {
        const int maximum = 32;
        var dot = value.IndexOf('.');
        return value.Length <= maximum && dot > 0 && dot < value.Length - 1
            && value.AsSpan(0, dot).IndexOfAnyExceptInRange('0', '9') < 0
            && value.AsSpan(dot + 1).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>Reads text without converting other JSON kinds into sender identities.</summary>
    /// <param name="element">The message.</param>
    /// <param name="name">The field.</param>
    /// <returns>The field or an empty string.</returns>
    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>Requires Slack's application-level success response.</summary>
    /// <param name="response">The decoded response.</param>
    /// <exception cref="InvalidOperationException">Slack refused the request.</exception>
    private static void RequireSuccess(JsonElement response)
    {
        if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            throw new InvalidOperationException("Slack refused the request. Check the account, membership, scopes and rate limits.");
        }
    }

    /// <summary>Returns only a complete Slack message array.</summary>
    /// <param name="response">The decoded response.</param>
    /// <returns>The bounded response messages.</returns>
    /// <exception cref="InvalidOperationException">Slack returned an unexpected payload.</exception>
    private static JsonElement Messages(JsonElement response)
    {
        RequireSuccess(response);
        if (!response.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array || messages.GetArrayLength() > PageSize)
        {
            throw new InvalidOperationException("Slack returned an unexpected message page.");
        }

        return messages;
    }

    /// <summary>Accepts only ordinary messages from the exact approved human.</summary>
    /// <param name="source">The approved sender.</param>
    /// <param name="message">The message.</param>
    /// <param name="posts">The accepted event list.</param>
    private static void Add(ChannelSource source, JsonElement message, List<ChannelPost> posts)
    {
        if (!IsHuman(source, message))
        {
            return;
        }

        var id = Text(message, Timestamp);
        var thread = Text(message, ThreadTimestamp);
        var text = Text(message, "text");
        thread = thread.Length == 0 ? id : thread;
        if (!IsTimestamp(id) || !IsTimestamp(thread) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (!posts.Exists(post => post.EventId == id))
        {
            posts.Add(new(id, thread, source.Sender, text));
        }
    }

    /// <summary>Requires an ordinary post by the approved human.</summary>
    /// <param name="source">The approved channel.</param>
    /// <param name="message">The candidate message.</param>
    /// <returns>Whether the message has an approved sender and kind.</returns>
    private static bool IsHuman(ChannelSource source, JsonElement message) =>
        message.ValueKind == JsonValueKind.Object && Text(message, "type") == "message" && Text(message, "user") == source.Sender
        && !message.TryGetProperty("subtype", out _) && !message.TryGetProperty("bot_id", out _);

    /// <summary>Writes plain text with mention syntax escaped and unfurling disabled.</summary>
    /// <param name="channel">The channel ID.</param>
    /// <param name="thread">The original thread.</param>
    /// <param name="text">The reviewed reply.</param>
    /// <returns>The JSON request content.</returns>
    private static ByteArrayContent Content(string channel, string thread, string text)
    {
        using var data = new MemoryStream();
        using (var writer = new Utf8JsonWriter(data))
        {
            writer.WriteStartObject();
            writer.WriteString("channel", channel);
            writer.WriteString(ThreadTimestamp, thread);
            writer.WriteString("text", text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal));
            writer.WriteString("parse", "none");
            writer.WriteBoolean("mrkdwn", false);
            writer.WriteBoolean("link_names", false);
            writer.WriteBoolean("unfurl_links", false);
            writer.WriteBoolean("unfurl_media", false);
            writer.WriteEndObject();
        }

        var content = new ByteArrayContent(data.ToArray());
        content.Headers.ContentType = new("application/json");
        return content;
    }

    /// <summary>Rotates reply polling while making at most one reply request per refresh.</summary>
    /// <param name="channel">The target channel.</param>
    /// <param name="threads">Recent threads.</param>
    /// <returns>The selected root timestamp.</returns>
    private string NextThread(string channel, List<string> threads)
    {
        lock (_threads)
        {
            var index = _threads.GetValueOrDefault(channel) % threads.Count;
            _threads[channel] = index + 1;
            return threads[index];
        }
    }

    /// <summary>Continues long threads beyond their first response page.</summary>
    /// <param name="key">The approved sender and thread.</param>
    /// <returns>The optional timestamp query.</returns>
    private string Oldest(string key)
    {
        lock (_threads)
        {
            return _replies.TryGetValue(key, out var timestamp) ? $"&oldest={timestamp}" : string.Empty;
        }
    }

    /// <summary>Advances after every returned message, including posts from other users.</summary>
    /// <param name="key">The approved sender and thread.</param>
    /// <param name="page">The chronological reply page.</param>
    private void Advance(string key, JsonElement page)
    {
        if (page.GetArrayLength() == 0 || !IsTimestamp(Text(page[page.GetArrayLength() - 1], Timestamp)))
        {
            return;
        }

        lock (_threads)
        {
            _replies[key] = Text(page[page.GetArrayLength() - 1], Timestamp);
        }
    }
}
