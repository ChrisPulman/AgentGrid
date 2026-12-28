// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads one approved Discord channel and returns reviewed replies with mentions disabled.</summary>
/// <param name="http">The bounded HTTP transport.</param>
internal sealed class DiscordChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>The maximum recent messages inspected.</summary>
    private const int PageSize = 100;

    /// <summary>The Discord message content limit.</summary>
    private const int MaximumReply = 2000;

    /// <summary>The channel ID member.</summary>
    private const string ChannelId = "channel_id";

    /// <summary>The message reference member.</summary>
    private const string Reference = "message_reference";

    /// <summary>The referenced message ID.</summary>
    private const string MessageId = "message_id";

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        RequireSource(source);
        using var request = Request(source, HttpMethod.Get, $"?limit={PageSize}");
        var response = await http.ReadAsync(request, token).ConfigureAwait(false);
        if (response.ValueKind != JsonValueKind.Array || response.GetArrayLength() > PageSize)
        {
            throw new InvalidOperationException("Discord returned an unexpected message page.");
        }

        List<ChannelPost> posts = [];
        foreach (var message in response.EnumerateArray())
        {
            Add(source, message, posts);
        }

        return [.. posts];
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        RequireSource(source);
        if (post.Sender != source.Sender || !IsId(post.ThreadId) || !IsId(post.EventId) || string.IsNullOrWhiteSpace(text) || text.Length > MaximumReply)
        {
            throw new InvalidOperationException("Choose a reviewed Discord message and a reply of up to 2000 characters.");
        }

        using var request = Request(source, HttpMethod.Post, string.Empty);
        request.Content = Content(source.Target, post.ThreadId, text);
        await http.SendAsync(request, token).ConfigureAwait(false);
    }

    /// <summary>Constructs an authenticated bot REST request to Discord.</summary>
    /// <param name="source">The approved channel.</param>
    /// <param name="method">The HTTP operation.</param>
    /// <param name="query">The fixed query suffix.</param>
    /// <returns>The disposable request.</returns>
    private static HttpRequestMessage Request(ChannelSource source, HttpMethod method, string query)
    {
        var request = new HttpRequestMessage(method, new Uri($"https://discord.com/api/v10/channels/{source.Target}/messages{query}"));
        request.Headers.Authorization = new("Bot", source.Credential);
        return request;
    }

    /// <summary>Checks channel and sender syntax before using either identity.</summary>
    /// <param name="source">The approved source.</param>
    /// <exception cref="InvalidOperationException">The source does not name a channel and human.</exception>
    private static void RequireSource(ChannelSource source)
    {
        if (source.Kind != ChannelKind.Discord || !IsId(source.Target) || !IsId(source.Sender) || string.IsNullOrWhiteSpace(source.Credential))
        {
            throw new InvalidOperationException("Choose Discord channel and human user IDs and a bot credential.");
        }
    }

    /// <summary>Checks a Discord snowflake without inserting untrusted URL characters.</summary>
    /// <param name="value">The decimal identifier.</param>
    /// <returns>Whether the identifier is valid.</returns>
    private static bool IsId(string value)
    {
        const int maximum = 20;
        return value.Length is > 0 and <= maximum && value[0] != '0' && ulong.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    /// <summary>Reads a string member without coercion.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The field.</param>
    /// <returns>The value or an empty string.</returns>
    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>Requires a regular or reply message from the exact approved human and channel.</summary>
    /// <param name="source">The approved source.</param>
    /// <param name="message">A recent message.</param>
    /// <param name="posts">The accepted events.</param>
    private static void Add(ChannelSource source, JsonElement message, List<ChannelPost> posts)
    {
        const int replyType = 19;
        if (!IsHuman(source, message))
        {
            return;
        }

        if (!message.TryGetProperty("type", out var kind) || !kind.TryGetInt32(out var type) || type is not (0 or replyType))
        {
            return;
        }

        var id = Text(message, "id");
        var text = Text(message, "content");
        var thread = Thread(message, type == replyType, source.Target, id);
        if (IsId(id) && IsId(thread) && !string.IsNullOrWhiteSpace(text))
        {
            posts.Add(new(id, thread, source.Sender, text));
        }
    }

    /// <summary>Rejects reply references that point outside the approved channel.</summary>
    /// <param name="message">The message.</param>
    /// <param name="reply">Whether it is a reply.</param>
    /// <param name="channel">The approved channel.</param>
    /// <param name="id">The message ID.</param>
    /// <returns>The reference or original ID.</returns>
    private static string Thread(JsonElement message, bool reply, string channel, string id)
    {
        if (!reply)
        {
            return id;
        }

        return message.TryGetProperty(Reference, out var reference) && reference.ValueKind == JsonValueKind.Object && Text(reference, ChannelId) == channel
            ? Text(reference, MessageId)
            : string.Empty;
    }

    /// <summary>Checks the human author and channel before inspecting message content.</summary>
    /// <param name="source">The approved source.</param>
    /// <param name="message">The candidate message.</param>
    /// <returns>Whether the sender is the approved human.</returns>
    private static bool IsHuman(ChannelSource source, JsonElement message) =>
        message.ValueKind == JsonValueKind.Object && Text(message, ChannelId) == source.Target && !message.TryGetProperty("webhook_id", out _)
        && message.TryGetProperty("author", out var author) && Text(author, "id") == source.Sender
        && (!author.TryGetProperty("bot", out var bot) || bot.ValueKind == JsonValueKind.False);

    /// <summary>Writes a direct reply that cannot ping users, roles or everyone.</summary>
    /// <param name="channel">The approved channel.</param>
    /// <param name="thread">The original message.</param>
    /// <param name="text">The reviewed content.</param>
    /// <returns>The JSON body.</returns>
    private static ByteArrayContent Content(string channel, string thread, string text)
    {
        using var data = new MemoryStream();
        using (var writer = new Utf8JsonWriter(data))
        {
            writer.WriteStartObject();
            writer.WriteString("content", text);
            writer.WriteStartObject("allowed_mentions");
            writer.WriteStartArray("parse");
            writer.WriteEndArray();
            writer.WriteBoolean("replied_user", false);
            writer.WriteEndObject();
            writer.WriteStartObject(Reference);
            writer.WriteString(ChannelId, channel);
            writer.WriteString(MessageId, thread);
            writer.WriteBoolean("fail_if_not_exists", true);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        var content = new ByteArrayContent(data.ToArray());
        content.Headers.ContentType = new("application/json");
        return content;
    }
}
