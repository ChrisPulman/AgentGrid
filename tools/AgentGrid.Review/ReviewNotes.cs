// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json.Nodes;

namespace AgentGrid.Review;

/// <summary>Validates model output and plans idempotent updates to the workflow's own inline comments.</summary>
internal sealed class ReviewNotes
{
    /// <summary>Identifies this integration's original review comments.</summary>
    private const string Marker = "<!-- agentgrid-inline-v1 -->";

    /// <summary>Maximum number of new inline notes per run.</summary>
    private const int Limit = 10;

    /// <summary>Unpublished notes by exact path and line.</summary>
    private readonly Dictionary<(string Path, int Line), string> _pending = [];

    /// <summary>Gets the notes that still need publishing.</summary>
    internal IReadOnlyDictionary<(string Path, int Line), string> Pending => _pending;

    /// <summary>Parses a complete response before making any change to GitHub.</summary>
    /// <param name="response">The final agent answer.</param>
    /// <param name="patch">The reviewed lines.</param>
    /// <returns>One validated finding per line.</returns>
    /// <exception cref="InvalidDataException">The output is malformed or outside the review scope.</exception>
    internal static ReviewNotes Parse(string response, ReviewPatch patch)
    {
        const int MaxMessage = 1500;
        var result = new ReviewNotes();
        if (JsonNode.Parse(response) is not JsonArray { Count: <= Limit } notes)
        {
            throw new InvalidDataException("Expected a short JSON array of findings.");
        }

        foreach (var note in notes)
        {
            if (note is null)
            {
                throw new InvalidDataException("The finding is empty.");
            }

            if ((string?)note["path"] is not { } path || (int?)note["line"] is not { } line || !patch.Contains(path, line)
                || (string?)note["message"] is not { Length: <= MaxMessage } message || string.IsNullOrWhiteSpace(message))
            {
                throw new InvalidDataException("Expected plain text for an added line.");
            }

            _ = result._pending.TryAdd((path, line), $"{Marker}\n**AgentGrid review**\n\n{Literal(message)}");
        }

        return result;
    }

    /// <summary>Formats untrusted output as an inert code block, with no mentions or embedded images.</summary>
    /// <param name="value">Text from the agent.</param>
    /// <returns>Markdown for GitHub.</returns>
    internal static string Literal(string value)
    {
        const int MinimumFence = 3;
        var length = MinimumFence;
        var run = 0;
        foreach (var character in value)
        {
            run = character == '~' ? run + 1 : 0;
            length = Math.Max(length, run + 1);
        }

        var fence = new string('~', length);
        return $"{fence}\n{value}\n{fence}";
    }

    /// <summary>Finds our redundant or outdated comments. Leaves human replies and unrelated comments alone.</summary>
    /// <param name="existing">A current comment.</param>
    /// <param name="sha">The approved revision.</param>
    /// <returns>The comment id to remove, or zero to keep it.</returns>
    internal long Reconcile(JsonNode existing, string sha)
    {
        if (!IsOriginal(existing)
            || (string?)existing["body"] is not { } body || !body.StartsWith(Marker, StringComparison.Ordinal))
        {
            return 0;
        }

        if ((string?)existing["original_commit_id"] == sha && (string?)existing["path"] is { } path && (int?)existing["line"] is { } line
            && _pending.TryGetValue((path, line), out var wanted) && wanted == body)
        {
            _ = _pending.Remove((path, line));
            return 0;
        }

        return (long)existing["id"]!;
    }

    /// <summary>Recognizes a top-level comment by the Actions account.</summary>
    /// <param name="comment">One review comment.</param>
    /// <returns>Whether it belongs to the bot.</returns>
    private static bool IsOriginal(JsonNode comment) => (string?)comment["user"]?["login"] == "github-actions[bot]" && comment["in_reply_to_id"] is null;
}
