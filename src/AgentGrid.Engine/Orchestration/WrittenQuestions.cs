// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Finds questions that an agent has written as text, although the user can only answer them on a card.</summary>
internal static class WrittenQuestions
{
    /// <summary>The answer that accepts what the agent suggests.</summary>
    internal const string Recommended = "As recommended";

    /// <summary>The longest line that can be the heading of the questions.</summary>
    private const int MaxHeading = 80;

    /// <summary>The marks around a heading or a bold word.</summary>
    private const string Marks = "#*_: \t";

    /// <summary>The headings, in lower case and without marks.</summary>
    private static readonly string[] _headings =
    [
        "questions", "question for you", "questions for you", "questions for the user", "open questions", "decisions for you", "decisions needed", "your decision", "your decisions",
        "please answer", "please decide", "i need your answer", "i need your answers", "i need your decision", "i need your decisions",
    ];

    /// <summary>The words that start a suggestion.</summary>
    private static readonly string[] _suggestions =
    [
        "I suggest", "I'd suggest", "I would suggest", "I recommend", "I'd recommend", "I would recommend",
        "My recommendation", "My suggestion", "Recommended:", "Recommendation:",
    ];

    /// <summary>The words that start a question with two answers.</summary>
    private static readonly string[] _choices = ["should", "shall", "is", "are", "do", "does", "can", "may", "will", "would"];

    /// <summary>Reads the list below the last heading that announces questions.</summary>
    /// <param name="text">What the agent has written.</param>
    /// <returns>The questions, or none.</returns>
    internal static AgentQuestion[] Read(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries);
        var questions = WrittenProposals.Read(lines);
        var start = Array.FindLastIndex(lines, IsHeading);
        var items = start < 0 ? [] : ListItems(lines.AsSpan(start + 1));

        // The question can also follow in the same line.
        var single = Array.FindLast(lines, static line => line.IndexOf(':', StringComparison.Ordinal) is > 0 and var end && IsHeading(line[..end]));
        if (single is not null)
        {
            items.Add(single[(single.IndexOf(':', StringComparison.Ordinal) + 1)..].TrimStart('*', ' '));
        }

        foreach (var item in items)
        {
            if (item.Contains('?', StringComparison.Ordinal))
            {
                questions.Add(Create(item));
            }
        }

        return [.. questions];
    }

    /// <summary>Checks whether a line announces questions.</summary>
    /// <param name="line">The line.</param>
    /// <returns>Whether it does.</returns>
    private static bool IsHeading(string line) =>
        line.Length is > 0 and < MaxHeading
        && Array.Exists(_headings, heading => line.AsSpan().Trim(Marks).Equals(heading, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts the lines of each entry of a list together. The list ends with the first paragraph that is not a part of it.</summary>
    /// <param name="lines">The lines below the heading.</param>
    /// <returns>The entries without their numbers.</returns>
    private static List<string> ListItems(ReadOnlySpan<string> lines)
    {
        var items = new List<string>();
        var isNew = false;
        foreach (var line in lines)
        {
            var content = SkipNumber(line);
            if (content.Length < line.Length)
            {
                items.Add(content);
            }
            else if (line.Length > 0 && (isNew || items.Count == 0 || line[0] is '#' or '`'))
            {
                break;
            }
            else if (line.Length > 0)
            {
                items[^1] = $"{items[^1]} {line}";
            }

            isNew = line.Length == 0;
        }

        return items;
    }

    /// <summary>Takes the number or bullet off an entry.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The rest, or the whole line when it does not start an entry.</returns>
    private static string SkipNumber(string line)
    {
        if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
        {
            return line[1..].TrimStart();
        }

        var digits = line.AsSpan().IndexOfAnyExceptInRange('0', '9');
        return digits > 0 && line.AsSpan(digits) is ['.' or ')', ' ', ..] ? line[(digits + 1)..].TrimStart() : line;
    }

    /// <summary>Makes a card of one entry.</summary>
    /// <param name="item">The entry.</param>
    /// <returns>The question.</returns>
    private static AgentQuestion Create(string item)
    {
        var title = string.Empty;
        if (item.StartsWith("**", StringComparison.Ordinal) && item.IndexOf("**", 1 + 1, StringComparison.Ordinal) is > 0 and var end && !item.AsSpan(0, end).Contains('?'))
        {
            title = item[..end].Trim(Marks.ToCharArray());
            item = item[end..].TrimStart(Marks.ToCharArray());
        }

        item = item.Replace("**", string.Empty, StringComparison.Ordinal);
        var options = new List<QuestionOption>();
        if (FindSuggestion(item) is { Length: > 0 } suggestion)
        {
            options.Add(new(Recommended, suggestion));
        }

        if (IsChoice(item))
        {
            options.Add(new("Yes", string.Empty));
            options.Add(new("No", string.Empty));
        }

        return new(title, item, IsMultiple: false, [.. options]);
    }

    /// <summary>Finds what the agent suggests.</summary>
    /// <param name="item">The entry.</param>
    /// <returns>The sentence, or an empty string.</returns>
    private static string FindSuggestion(string item)
    {
        foreach (var words in _suggestions)
        {
            var start = item.IndexOf(words, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                continue;
            }

            var end = item.IndexOf(". ", start, StringComparison.Ordinal);
            return end < 0 ? item[start..] : item[start..(end + 1)];
        }

        return string.Empty;
    }

    /// <summary>Checks whether yes and no answer a question.</summary>
    /// <param name="item">The entry.</param>
    /// <returns>Whether they do.</returns>
    private static bool IsChoice(string item)
    {
        var question = item.AsSpan(0, item.IndexOf('?', StringComparison.Ordinal));
        var space = question.IndexOf(' ');
        return space > 0
            && !question.Contains(" or ", StringComparison.OrdinalIgnoreCase)
            && Array.Exists(_choices, word => item.AsSpan(0, space).Equals(word, StringComparison.OrdinalIgnoreCase));
    }
}
