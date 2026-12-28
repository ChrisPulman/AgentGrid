// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Reads bounded user and assistant text from explicitly selected JSONL history.</summary>
internal static class SessionTranscriptReader
{
    /// <summary>The most text held for one transcript.</summary>
    private const int MaximumText = 128_000;

    /// <summary>The longest title.</summary>
    private const int MaximumTitle = 160;

    /// <summary>The asynchronous input buffer.</summary>
    private const int BufferSize = 4096;

    /// <summary>The maximum JSON nesting depth.</summary>
    private const int MaximumDepth = 32;

    /// <summary>Reads one file without executing provider tools or importing reasoning.</summary>
    /// <param name="path">The approved source file.</param>
    /// <param name="origin">Its explicit provenance.</param>
    /// <param name="token">Cancels reading.</param>
    /// <returns>A preview without changing either source or Master storage.</returns>
    /// <exception cref="IOException">The source exceeds the preview limits.</exception>
    internal static async Task<ImportedSession?> ReadAsync(string path, SessionImportOrigin origin, CancellationToken token)
    {
        using var input = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufferSize, FileOptions.Asynchronous));
        var text = new StringBuilder();
        var session = string.Empty;
        var folder = string.Empty;
        var title = string.Empty;
        var count = 0;
        while (await input.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            count++;
            if (count > SessionImporter.MaximumLines || text.Length >= MaximumText)
            {
                throw new IOException("The transcript exceeds the preview limit. Export a smaller session.");
            }

            ReadLine(line, origin.Kind, text, ref session, ref folder, ref title);
        }

        return text.Length == 0 ? null : Create(path, origin, session, folder, title, text.ToString());
    }

    /// <summary>Reads one record and accepts only visible conversation content.</summary>
    /// <param name="line">One JSON object.</param>
    /// <param name="kind">The selected parser.</param>
    /// <param name="text">The visible transcript.</param>
    /// <param name="session">The native session.</param>
    /// <param name="folder">The workspace.</param>
    /// <param name="title">The first prompt.</param>
    private static void ReadLine(string line, AgentKind kind, StringBuilder text, ref string session, ref string folder, ref string title)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        using var document = JsonDocument.Parse(line, new() { MaxDepth = MaximumDepth });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var message = kind == AgentKind.Codex ? CodexMessage(root, ref session, ref folder) : ClaudeMessage(root, ref session, ref folder);
        Append(message, text, ref title);
    }

    /// <summary>Finds Codex session metadata or a visible response message.</summary>
    /// <param name="root">The record.</param>
    /// <param name="session">The native identifier.</param>
    /// <param name="folder">The workspace.</param>
    /// <returns>The message, or an undefined element.</returns>
    private static JsonElement CodexMessage(JsonElement root, ref string session, ref string folder)
    {
        var recordType = ReadString(root, "type");
        if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        if (recordType == "session_meta")
        {
            SetSession(ReadString(payload, "session_id") is { Length: > 0 } sessionKey ? sessionKey : ReadString(payload, "id"), ref session);
            folder = ReadString(payload, "cwd");
            return default;
        }

        return recordType == "response_item" && ReadString(payload, "type") == "message" ? payload : default;
    }

    /// <summary>Finds Claude visible conversation records.</summary>
    /// <param name="root">The record.</param>
    /// <param name="session">The native identifier.</param>
    /// <param name="folder">The workspace.</param>
    /// <returns>The message, or an undefined element.</returns>
    private static JsonElement ClaudeMessage(JsonElement root, ref string session, ref string folder)
    {
        if (Flag(root, "isMeta") || Flag(root, "isCompactSummary") || Flag(root, "isSidechain"))
        {
            return default;
        }

        var id = ReadString(root, "sessionId");
        var cwd = ReadString(root, "cwd");
        SetSession(id, ref session);
        folder = cwd.Length > 0 ? cwd : folder;
        var type = ReadString(root, "type");
        return type is "user" or "assistant" && root.TryGetProperty("message", out var message)
            && message.ValueKind == JsonValueKind.Object && ReadString(message, "role") == type ? message : default;
    }

    /// <summary>Identifies provider-only records without accepting truthy strings.</summary>
    /// <param name="record">The source object.</param>
    /// <param name="name">The metadata flag.</param>
    /// <returns>Whether the flag was explicitly set.</returns>
    private static bool Flag(JsonElement record, string name) => record.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;

    /// <summary>Rejects a file that mixes native session identifiers.</summary>
    /// <param name="id">The identifier reported by this record.</param>
    /// <param name="session">The identifier already observed.</param>
    /// <exception cref="JsonException">Two different native sessions are mixed in one file.</exception>
    private static void SetSession(string id, ref string session)
    {
        if (id.Length == 0)
        {
            return;
        }

        if (session.Length > 0 && session != id)
        {
            throw new JsonException("This source mixes multiple native sessions. Choose a separate transcript for each session.");
        }

        session = id;
    }

    /// <summary>Appends a visible message while treating all imported words as data.</summary>
    /// <param name="message">The message.</param>
    /// <param name="text">The transcript.</param>
    /// <param name="title">The first user message.</param>
    /// <exception cref="IOException">The visible transcript exceeds the preview limit.</exception>
    private static void Append(JsonElement message, StringBuilder text, ref string title)
    {
        if (message.ValueKind != JsonValueKind.Object || ReadString(message, "role") is not ("user" or "assistant")
            || !message.TryGetProperty("content", out var content))
        {
            return;
        }

        var value = Content(content, UserKinds(message));
        if (value.Length == 0)
        {
            return;
        }

        if (value.Length + text.Length > MaximumText)
        {
            throw new IOException("The transcript exceeds the text limit. Export a smaller session.");
        }

        var role = ReadString(message, "role");
        if (title.Length == 0 && role == "user")
        {
            title = value[..Math.Min(value.Length, MaximumTitle)].Replace('\n', ' ');
        }

        _ = text.Append(role).AppendLine().AppendLine(value).AppendLine();
    }

    /// <summary>Reads per-block attribution for new Codex user messages.</summary>
    /// <param name="message">One visible-role candidate.</param>
    /// <returns>The original kind array or an undefined element for older transcripts.</returns>
    private static JsonElement UserKinds(JsonElement message) =>
        ReadString(message, "role") == "user"
        && message.TryGetProperty("internal_chat_message_metadata_passthrough", out var metadata)
        && metadata.ValueKind == JsonValueKind.Object && metadata.TryGetProperty("content_item_kinds", out var kinds)
            ? kinds
            : default;

    /// <summary>Extracts only plain text blocks, excluding tool results and thinking.</summary>
    /// <param name="content">The message body.</param>
    /// <param name="kinds">Optional attribution of user blocks.</param>
    /// <returns>Its visible text.</returns>
    private static string Content(JsonElement content, JsonElement kinds)
    {
        if (content.ValueKind == JsonValueKind.String)
        {
            return IsVisibleBlock(kinds, 0) ? content.GetString() ?? string.Empty : string.Empty;
        }

        var result = new StringBuilder();
        if (content.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var block in content.EnumerateArray())
            {
                if (IsVisibleBlock(kinds, index) && IsTextBlock(block))
                {
                    _ = result.AppendLine(ReadString(block, "text"));
                }

                index++;
            }
        }

        return result.ToString().Trim();
    }

    /// <summary>Distinguishes displayable text from tools and reasoning blocks.</summary>
    /// <param name="block">One content block.</param>
    /// <returns>Whether this is plain text.</returns>
    private static bool IsTextBlock(JsonElement block) =>
        block.ValueKind == JsonValueKind.Object && ReadString(block, "type") is "text" or "input_text" or "output_text";

    /// <summary>Excludes injected project instructions and environment context labelled as user input.</summary>
    /// <param name="kinds">The optional Codex attribution array.</param>
    /// <param name="index">The content block index.</param>
    /// <returns>Whether this block is visible user text or a legacy block.</returns>
    private static bool IsVisibleBlock(JsonElement kinds, int index) =>
        kinds.ValueKind == JsonValueKind.Undefined || (kinds.ValueKind == JsonValueKind.Array
        && index < kinds.GetArrayLength() && kinds[index].ValueKind == JsonValueKind.String && kinds[index].ValueEquals("user.text"));

    /// <summary>Reads a bounded string without converting other JSON types.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The string or an empty value.</returns>
    private static string ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>Creates a stable import for reimport without duplicates.</summary>
    /// <param name="path">The source.</param>
    /// <param name="origin">The provenance.</param>
    /// <param name="session">The native session.</param>
    /// <param name="folder">The workspace.</param>
    /// <param name="title">The first prompt.</param>
    /// <param name="text">The bounded visible transcript.</param>
    /// <returns>The preview.</returns>
    private static ImportedSession Create(string path, SessionImportOrigin origin, string session, string folder, string title, string text) =>
        new(
            SessionImporter.Identity(origin, session.Length > 0 ? session : path),
            origin.Kind,
            origin.HostId,
            origin.InstallationId,
            origin.Account,
            origin.ProjectId,
            path,
            folder,
            session,
            title.Length > 0 ? title : Path.GetFileName(path),
            text,
            File.GetLastWriteTimeUtc(path),
            false);
}
