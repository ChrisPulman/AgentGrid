// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.App.Services.Connectors;

/// <summary>Reads approved Telegram text messages without acknowledging other chats.</summary>
/// <param name="http">The bounded HTTP transport.</param>
internal sealed class TelegramChannel(ChannelHttp http) : IServiceChannel
{
    /// <summary>The largest plain-text reply Telegram accepts.</summary>
    private const int MaximumReply = 4096;

    /// <summary>The Telegram message identifier property.</summary>
    private const string MessageId = "message_id";

    /// <summary>Permitted Bot API credential suffix characters.</summary>
    private static readonly System.Buffers.SearchValues<char> _credentialChars = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-");

    /// <inheritdoc/>
    public async Task<ChannelPost[]> ReadAsync(ChannelSource source, CancellationToken token)
    {
        RequireSource(source);
        using var request = Request(source, "getUpdates", [new("timeout", "0"), new("limit", "100")]);
        var answer = await http.ReadAsync(request, token).ConfigureAwait(false);
        RequireSuccess(answer);
        if (!answer.TryGetProperty("result", out var updates) || updates.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Telegram returned an invalid update list.");
        }

        List<ChannelPost> posts = [];
        foreach (var update in updates.EnumerateArray())
        {
            if (ReadPost(source, update) is { } post)
            {
                posts.Add(post);
            }
        }

        return [.. posts];
    }

    /// <inheritdoc/>
    public async Task SendAsync(ChannelSource source, ChannelPost post, string text, CancellationToken token)
    {
        RequireSource(source);
        var parts = post.ThreadId.Split('/');
        if (post.Sender != source.Sender || parts.Length != 2 || !Number(parts[0], false) || !Number(parts[1], true)
            || !Number(post.EventId, true) || string.IsNullOrWhiteSpace(text) || text.Length > MaximumReply)
        {
            throw new InvalidOperationException("Choose a reviewed Telegram message and a reply up to 4096 characters.");
        }

        List<KeyValuePair<string, string>> fields =
        [
            new("chat_id", source.Target),
            new("text", text),
            new("reply_parameters", $"{{\"message_id\":{parts[1]},\"allow_sending_without_reply\":false}}"),
        ];
        if (parts[0] != "0")
        {
            fields.Add(new("message_thread_id", parts[0]));
        }

        using var request = Request(source, "sendMessage", fields);
        RequireSuccess(await http.ReadAsync(request, token).ConfigureAwait(false));
    }

    /// <summary>Accepts only concrete chat, sender and bot identifiers.</summary>
    /// <param name="source">The owner-approved endpoint.</param>
    /// <exception cref="InvalidOperationException">A configured identifier is malformed.</exception>
    private static void RequireSource(ChannelSource source)
    {
        var colon = source.Credential.IndexOf(':');
        const int maximumCredential = 256;
        if (!long.TryParse(source.Target, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var chat) || chat == 0
            || !Number(source.Sender, true) || colon <= 0 || source.Credential.Length > maximumCredential
            || !Number(source.Credential[..colon], true))
        {
            throw new InvalidOperationException("Configure a numeric Telegram chat, sender ID and bot credential.");
        }

        var suffix = source.Credential.AsSpan(colon + 1);
        if (suffix.IsEmpty || suffix.ContainsAnyExcept(_credentialChars))
        {
            throw new InvalidOperationException("The Telegram bot credential is malformed.");
        }
    }

    /// <summary>Extracts one ordinary message from the configured sender and chat.</summary>
    /// <param name="source">The approved identity.</param>
    /// <param name="update">The authenticated API update.</param>
    /// <returns>The candidate for durable deduplication or no candidate.</returns>
    private static ChannelPost? ReadPost(ChannelSource source, JsonElement update) =>
        !update.TryGetProperty("message", out var message) || !IsSender(source, message)
            || !message.TryGetProperty("chat", out var chat) || Id(chat, "id") != source.Target
            || !message.TryGetProperty("text", out var body) || body.ValueKind != JsonValueKind.String
            ? null
            : CreatePost(source, update, message, body.GetString() ?? string.Empty);

    /// <summary>Requires the exact approved human identity.</summary>
    /// <param name="source">The approved identity.</param>
    /// <param name="message">The ordinary message.</param>
    /// <returns>Whether the message is from the permitted person.</returns>
    private static bool IsSender(ChannelSource source, JsonElement message) => message.TryGetProperty("from", out var sender)
        && Id(sender, "id") == source.Sender && sender.TryGetProperty("is_bot", out var bot) && bot.ValueKind == JsonValueKind.False;

    /// <summary>Uses stable update IDs and preserves the original reply target.</summary>
    /// <param name="source">The approved sender.</param>
    /// <param name="update">The API update.</param>
    /// <param name="message">The ordinary message.</param>
    /// <param name="text">Plain text.</param>
    /// <returns>The event with its forum topic and root message.</returns>
    private static ChannelPost? CreatePost(ChannelSource source, JsonElement update, JsonElement message, string text)
    {
        var id = Id(update, "update_id");
        var root = message.TryGetProperty("reply_to_message", out var reply) ? Id(reply, MessageId) : Id(message, MessageId);
        var topic = Id(message, "message_thread_id");
        topic = topic.Length == 0 ? "0" : topic;
        return !Number(id, true) || !Number(root, true) || !Number(topic, false) || string.IsNullOrWhiteSpace(text)
            ? null
            : new(id, $"{topic}/{root}", source.Sender, text);
    }

    /// <summary>Reads an API integer without accepting a string-encoded identifier.</summary>
    /// <param name="value">The containing object.</param>
    /// <param name="name">The numeric property.</param>
    /// <returns>The canonical integer or an empty value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Id(JsonElement value, string name) => value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var id)
        ? id.ToString(CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>Checks numeric identifiers used in form bodies.</summary>
    /// <param name="text">The identifier.</param>
    /// <param name="positive">Whether zero is invalid.</param>
    /// <returns>Whether the value has canonical unsigned integer syntax.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Number(string text, bool positive) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && value >= (positive ? 1 : 0) && text == value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Constructs a request to Telegram's fixed TLS endpoint.</summary>
    /// <param name="source">The owner's credential.</param>
    /// <param name="method">A fixed Bot API method.</param>
    /// <param name="fields">The form body.</param>
    /// <returns>The request whose lifetime belongs to the caller.</returns>
    private static HttpRequestMessage Request(ChannelSource source, string method, IEnumerable<KeyValuePair<string, string>> fields) =>
        new(HttpMethod.Post, $"https://api.telegram.org/bot{source.Credential}/{method}") { Content = new FormUrlEncodedContent(fields) };

    /// <summary>Rejects API errors without exposing server messages that may contain credentials.</summary>
    /// <param name="answer">The Bot API envelope.</param>
    /// <exception cref="InvalidOperationException">The API refused the operation.</exception>
    private static void RequireSuccess(JsonElement answer)
    {
        if (!answer.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
        {
            throw new InvalidOperationException("Telegram refused the operation. Check the bot, chat access and webhook configuration.");
        }
    }
}
