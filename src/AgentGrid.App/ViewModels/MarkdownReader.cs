// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Divides Markdown into paragraphs, fenced code, lists, quotations and tables.</summary>
internal static class MarkdownReader
{
    /// <summary>The deepest level that is moved to the right.</summary>
    private const int MaxLevel = 5;

    /// <summary>The number of spaces for one level of a list.</summary>
    private const int LevelWidth = 2;

    /// <summary>The number of signs that make a line across the page.</summary>
    private const int MinRule = 3;

    /// <summary>The fewest characters that can open a fenced block.</summary>
    private const int MinFence = 3;

    /// <summary>The greatest allowed indentation of a fence.</summary>
    private const int MaxFenceIndent = 3;

    /// <summary>The signs below the head of a table.</summary>
    private static readonly SearchValues<char> _tableSigns = SearchValues.Create("|-: \t\r");

    /// <summary>Reads a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Its parts.</returns>
    internal static List<MarkdownBlock> Read(string text)
    {
        var blocks = new List<MarkdownBlock>();
        var lines = text.Split('\n');
        var isOpen = false;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd();
            var fence = ReadFence(line);
            if (fence.Length >= MinFence)
            {
                blocks.Add(ReadCode(lines, ref index, fence));
                isOpen = false;
                continue;
            }

            if (IsTable(lines, index))
            {
                var start = index;
                while (index + 1 < lines.Length && IsRow(lines[index + 1]))
                {
                    index++;
                }

                blocks.Add(new(MarkdownKind.Table, string.Join('\n', lines, start, index - start + 1)));
                isOpen = false;
                continue;
            }

            if (line.Length > 0)
            {
                Add(blocks, line, isOpen);
            }

            isOpen = line.Length > 0 && blocks[^1].Kind is not (MarkdownKind.Rule or MarkdownKind.Heading);
        }

        return blocks;
    }

    /// <summary>Divides a row of a table.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The text of its cells.</returns>
    internal static List<string> ReadCells(string row)
    {
        var line = row.AsSpan().Trim();
        line = line.StartsWith('|') ? line[1..] : line;
        var cells = new List<string>();
        var start = 0;
        var isCode = false;
        for (var index = 0; index < line.Length; index++)
        {
            isCode ^= line[index] == '`';
            if (line[index] != '|' || isCode || (index > 0 && line[index - 1] == '\\'))
            {
                continue;
            }

            cells.Add(Clean(line[start..index]));
            start = index + 1;
        }

        if (start < line.Length)
        {
            cells.Add(Clean(line[start..]));
        }

        return cells;

        static string Clean(ReadOnlySpan<char> cell) => cell.Trim().ToString().Replace("\\|", "|", StringComparison.Ordinal);
    }

    /// <summary>Reads a literal fenced block through its closing fence or the end of the document.</summary>
    /// <param name="lines">The source lines.</param>
    /// <param name="index">The opening fence index, updated to the closing fence.</param>
    /// <param name="fence">The opening fence.</param>
    /// <returns>The literal code block.</returns>
    private static MarkdownBlock ReadCode(string[] lines, ref int index, string fence)
    {
        var start = ++index;
        while (index < lines.Length && !ClosesFence(lines[index], fence))
        {
            index++;
        }

        return new(MarkdownKind.Code, string.Join('\n', lines, start, index - start));
    }

    /// <summary>Reads a fence with at most three leading spaces.</summary>
    /// <param name="line">The source line.</param>
    /// <returns>The run of fence characters.</returns>
    private static string ReadFence(string line)
    {
        var source = line.AsSpan().TrimStart(' ');
        if (line.Length - source.Length > MaxFenceIndent || source.IsEmpty || source[0] is not ('`' or '~'))
        {
            return string.Empty;
        }

        var length = 1;
        while (length < source.Length && source[length] == source[0])
        {
            length++;
        }

        return source[0] == '`' && source[length..].Contains('`') ? string.Empty : source[..length].ToString();
    }

    /// <summary>Checks that a closing fence matches and has no trailing information string.</summary>
    /// <param name="line">The source line.</param>
    /// <param name="fence">The opening fence.</param>
    /// <returns>Whether the block ends here.</returns>
    private static bool ClosesFence(string line, string fence)
    {
        var closing = ReadFence(line);
        return closing.Length >= fence.Length && closing[0] == fence[0] && line.Trim().Length == closing.Length;
    }

    /// <summary>Checks whether a line is a row of a table.</summary>
    /// <param name="line">The line.</param>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRow(string line) => line.AsSpan().TrimStart().StartsWith('|');

    /// <summary>Checks whether a table starts here. The line below its head has only signs.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="index">The line of the head.</param>
    /// <returns>Whether one starts.</returns>
    private static bool IsTable(string[] lines, int index) =>
        index + 1 < lines.Length
        && IsRow(lines[index])
        && IsRow(lines[index + 1])
        && lines[index + 1].Contains("--", StringComparison.Ordinal)
        && !lines[index + 1].AsSpan().ContainsAnyExcept(_tableSigns);

    /// <summary>Adds a line, as a part of its own or to the part before.</summary>
    /// <param name="blocks">The parts so far.</param>
    /// <param name="line">The line.</param>
    /// <param name="isOpen">Whether the part before can go on.</param>
    private static void Add(List<MarkdownBlock> blocks, string line, bool isOpen)
    {
        var block = ReadLine(line);
        if (!isOpen || block.Kind is not (MarkdownKind.Text or MarkdownKind.Quote))
        {
            blocks.Add(block);
            return;
        }

        var last = blocks[^1];
        if (block.Kind == MarkdownKind.Quote && last.Kind != MarkdownKind.Quote)
        {
            blocks.Add(block);
            return;
        }

        // The next line of an entry belongs to its sentence.
        blocks[^1] = last with { Text = last.Text + (last.Kind == MarkdownKind.Item ? ' ' : '\n') + block.Text };
    }

    /// <summary>Finds out what a line is.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The part.</returns>
    private static MarkdownBlock ReadLine(string line)
    {
        var text = line.AsSpan().TrimStart();
        if (IsRule(text))
        {
            return new(MarkdownKind.Rule, string.Empty);
        }

        if (text[0] == '>')
        {
            return new(MarkdownKind.Quote, text[1..].Trim().ToString());
        }

        var signs = text.IndexOfAnyExcept('#');
        if (signs > 0 && text[signs] == ' ')
        {
            return new(MarkdownKind.Heading, text[signs..].Trim().ToString());
        }

        var width = MeasureMarker(text);
        return width == 0 ? new(MarkdownKind.Text, text.ToString()) : ReadItem(text, width, line.Length - text.Length);
    }

    /// <summary>Reads an entry of a list.</summary>
    /// <param name="text">The line without the space before it.</param>
    /// <param name="width">The length of the bullet or number.</param>
    /// <param name="indent">The space before it.</param>
    /// <returns>The entry.</returns>
    private static MarkdownBlock ReadItem(ReadOnlySpan<char> text, int width, int indent)
    {
        var marker = width == 1 ? "•" : text[..width].ToString();
        var content = text[width..].TrimStart();
        if (content.StartsWith("[ ] ", StringComparison.Ordinal))
        {
            marker = "☐";
            content = content["[ ] ".Length..];
        }
        else if (content.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
        {
            marker = "☑";
            content = content["[x] ".Length..];
        }

        return new(MarkdownKind.Item, content.ToString(), Math.Min(indent / LevelWidth, MaxLevel), marker);
    }

    /// <summary>Measures the bullet or number of an entry.</summary>
    /// <param name="text">The line.</param>
    /// <returns>Its length, or 0 when the line is not an entry.</returns>
    private static int MeasureMarker(ReadOnlySpan<char> text)
    {
        if (text is ['-' or '*' or '+', ' ', ..])
        {
            return 1;
        }

        var digits = text.IndexOfAnyExceptInRange('0', '9');
        return digits > 0 && text[digits..] is ['.' or ')', ' ', ..] ? digits + 1 : 0;
    }

    /// <summary>Checks whether a line is a line across the page.</summary>
    /// <param name="text">The line.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsRule(ReadOnlySpan<char> text) =>
        text.Length >= MinRule && text[0] is '-' or '*' or '_' && !text.ContainsAnyExcept(text[0], ' ') && text.Count(text[0]) >= MinRule;
}
