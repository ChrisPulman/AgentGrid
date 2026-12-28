// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.App.Views;

namespace AgentGrid.App.ViewModels;

/// <summary>Captures bounded completed reply fences without executing their contents.</summary>
internal sealed partial class Transcript
{
    /// <summary>The maximum UTF-8 document and envelope size.</summary>
    private const int ReplyLimit = 65_536;

    /// <summary>The bounded document being collected.</summary>
    private readonly StringBuilder _replyText = new();

    /// <summary>The bounded current line, including possible closing fence text.</summary>
    private readonly StringBuilder _replyLine = new();

    /// <summary>The reply fence currently being collected.</summary>
    private string? _replyLanguage;

    /// <summary>Whether a captured document exceeded its bound.</summary>
    private bool _replyOverflow;

    /// <summary>Validates reply fields before a transcript entry can expose them.</summary>
    /// <param name="html">The source document.</param>
    /// <param name="fallback">The alternative text.</param>
    /// <param name="result">The serialized tool result.</param>
    /// <param name="server">The trusted server identity.</param>
    /// <returns>The validated reply, or null for invalid content.</returns>
    private static ReplyContent? CreateReply(string html, string fallback, string result, string server)
    {
        if (string.IsNullOrWhiteSpace(html) || !IsBounded(html) || !IsBounded(fallback) || !IsBounded(result) || !IsBounded(server))
        {
            return null;
        }

        if (result.Length > 0)
        {
            try
            {
                using var document = JsonDocument.Parse(result);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return new(html, string.IsNullOrWhiteSpace(fallback) ? ReadableHtml(html) : fallback, result, server);
    }

    /// <summary>Checks the encoded size without allocating encoded bytes.</summary>
    /// <param name="value">The text.</param>
    /// <returns>Whether the text fits.</returns>
    private static bool IsBounded(string value) => value is { Length: <= ReplyLimit } && Encoding.UTF8.GetByteCount(value) <= ReplyLimit;

    /// <summary>Extracts inert readable text, omitting executable and styling bodies.</summary>
    /// <param name="html">The source document.</param>
    /// <returns>Plain text suitable for assistive technology.</returns>
    private static string ReadableHtml(string html)
    {
        var decoded = HtmlReadingText.Read(html);
        var words = decoded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? "Interactive reply" : string.Join(' ', words);
    }

    /// <summary>Reads a named MCP resource array.</summary>
    /// <param name="root">The object envelope.</param>
    /// <param name="property">The array property name.</param>
    /// <param name="source">The original tool result.</param>
    /// <returns>The first recognized resource.</returns>
    private static ReplyContent? ReadResourceArray(JsonElement root, string property, string source)
    {
        if (!root.TryGetProperty(property, out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var entry in entries.EnumerateArray())
        {
            var payload = entry;
            if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("resource", out var embedded))
            {
                payload = embedded;
            }

            if (ReadResourceHtml(payload) is { } html)
            {
                return CreateReply(html, string.Empty, source, string.Empty);
            }
        }

        return null;
    }

    /// <summary>Reads HTML only from an MCP application resource.</summary>
    /// <param name="payload">The resource object.</param>
    /// <returns>The document when its MIME type matches.</returns>
    private static string? ReadResourceHtml(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("mimeType", out var mime) || mime.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var mimeType = mime.GetString()?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (!string.Equals(mimeType, "text/html;profile=mcp-app", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return payload.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
    }

    /// <summary>Collects a bounded fragment of one reply line.</summary>
    /// <param name="text">The fragment.</param>
    private void AppendReplyLine(ReadOnlySpan<char> text)
    {
        var available = ReplyLimit + 1 - _replyLine.Length;
        _ = _replyLine.Append(text[..Math.Min(available, text.Length)]);
        _replyOverflow |= text.Length > available;
    }

    /// <summary>Processes a complete reply line or a final unterminated line.</summary>
    /// <param name="newline">Whether the line ended with a newline.</param>
    private void FinishReplyLine(bool newline)
    {
        var line = _replyLine.ToString().TrimEnd('\r');
        _ = _replyLine.Clear();
        if (line.Trim().Equals(Fence, StringComparison.Ordinal))
        {
            var source = _replyText.ToString().TrimEnd('\n');
            var reply = !_replyOverflow && IsBounded(source) ? ParseReply(source) : null;
            Items.Add(reply is null ? new(ItemKind.Code, _replyOverflow ? "Reply exceeds the 65536-byte limit." : source) : new(ItemKind.Answer, reply.Fallback) { Reply = reply });
            ResetReply();
            _kind = ItemKind.Answer;
            return;
        }

        var available = ReplyLimit + 1 - _replyText.Length;
        _ = _replyText.Append(line.AsSpan(0, Math.Min(available, line.Length)));
        _replyOverflow |= line.Length > available;
        if (newline && _replyText.Length <= ReplyLimit)
        {
            _ = _replyText.Append('\n');
        }
    }

    /// <summary>Recognizes raw HTML or an MCP resource envelope.</summary>
    /// <param name="source">The bounded source.</param>
    /// <returns>The reply if recognized.</returns>
    private ReplyContent? ParseReply(string source)
    {
        if (_replyLanguage == "html" || source.AsSpan().TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            return CreateReply(source, string.Empty, string.Empty, string.Empty);
        }

        try
        {
            using var document = JsonDocument.Parse(source);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                ? ReadResourceArray(root, "content", source) ?? ReadResourceArray(root, "contents", source)
                : null;
        }
        catch (JsonException)
        {
            // Malformed envelopes remain ordinary code.
        }

        return null;
    }

    /// <summary>Discards any pending reply capture.</summary>
    private void ResetReply()
    {
        _replyLanguage = null;
        _replyOverflow = false;
        _ = _replyText.Clear();
        _ = _replyLine.Clear();
    }
}
