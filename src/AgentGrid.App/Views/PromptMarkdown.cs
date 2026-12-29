// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Retains source positions while translating Markdown into editor formatting.</summary>
internal static class PromptMarkdown
{
    /// <summary>Bounds the work performed synchronously during a keystroke.</summary>
    private const int MaxLength = 200_000;

    /// <summary>The largest recursively parsed inline source line.</summary>
    private const int MaxInlineLength = 8_000;

    /// <summary>The shortest code fence and its maximum indentation.</summary>
    private const int FenceSize = 3;

    /// <summary>The largest Markdown heading level.</summary>
    private const int MaxHeading = 6;

    /// <summary>Reads styles without removing any source characters.</summary>
    /// <param name="text">The exact editable source.</param>
    /// <returns>One role combination per UTF-16 source character.</returns>
    internal static PromptFormat[] Read(string text)
    {
        if (text.Length > MaxLength)
        {
            return [];
        }

        var styles = new PromptFormat[text.Length];
        var fenceSign = '\0';
        var fenceLength = 0;
        for (var start = 0; start < text.Length;)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end;
            var line = text.AsSpan(start, end - start).TrimEnd('\r');
            var content = line.TrimStart(' ');
            var indent = line.Length - content.Length;
            var run = FenceRun(content, indent);

            if (fenceLength > 0)
            {
                var closes = ClosesFence(content, run, fenceSign, fenceLength);
                Array.Fill(styles, closes ? PromptFormat.Muted : PromptFormat.Code, start, end - start);
                if (closes)
                {
                    fenceLength = 0;
                }
            }
            else if (OpensFence(content, run))
            {
                fenceSign = content[0];
                fenceLength = run;
                Array.Fill(styles, PromptFormat.Muted, start, end - start);
            }
            else
            {
                ReadLine(text, styles, start, line.Length, indent);
            }

            start = end + 1;
        }

        return styles;
    }

    /// <summary>Checks the editing context independently of the live layout's document size limit.</summary>
    /// <param name="before">Source before the replacement.</param>
    /// <param name="after">Source after the replacement.</param>
    /// <returns>Whether to preserve the input verbatim.</returns>
    internal static bool IsLiteral(ReadOnlySpan<char> before, ReadOnlySpan<char> after)
    {
        var lineStart = before.LastIndexOf('\n') + 1;
        if (InsideFence(before[..lineStart]))
        {
            return true;
        }

        var next = after.IndexOf('\n');
        var left = before[lineStart..];
        var right = next < 0 ? after : after[..next];
        if (left.Length + right.Length >= MaxInlineLength)
        {
            // The live editor leaves very long lines unparsed. Preserve their source too.
            return true;
        }

        var formats = Read(string.Concat(left, "x", right));
        return (formats[left.Length] & (PromptFormat.Code | PromptFormat.Muted | PromptFormat.Link)) != 0;
    }

    /// <summary>Scans only block delimiters, without allocating a style map for the entire draft.</summary>
    /// <param name="before">Complete lines preceding the edit.</param>
    /// <returns>Whether the last opening fence is still active.</returns>
    private static bool InsideFence(ReadOnlySpan<char> before)
    {
        var sign = '\0';
        var length = 0;
        foreach (var line in before.EnumerateLines())
        {
            var content = line.TrimStart(' ');
            var run = FenceRun(content, line.Length - content.Length);
            if (run < FenceSize)
            {
                continue;
            }

            if (length == 0 && OpensFence(content, run))
            {
                sign = content[0];
                length = run;
            }
            else if (length > 0 && ClosesFence(content, run, sign, length))
            {
                length = 0;
            }
        }

        return length > 0;
    }

    /// <summary>Counts a possible code fence after its indentation.</summary>
    /// <param name="content">The nonindented line.</param>
    /// <param name="indent">The indentation width.</param>
    /// <returns>The possible fence length.</returns>
    private static int FenceRun(ReadOnlySpan<char> content, int indent)
    {
        if (indent > FenceSize || content.IsEmpty || content[0] is not ('`' or '~'))
        {
            return 0;
        }

        var run = content.IndexOfAnyExcept(content[0]);
        return run < 0 ? content.Length : run;
    }

    /// <summary>Recognizes an opening fence without backticks in its info string.</summary>
    /// <param name="content">The nonindented line.</param>
    /// <param name="run">The possible fence length.</param>
    /// <returns>Whether a code block starts here.</returns>
    private static bool OpensFence(ReadOnlySpan<char> content, int run) => run >= FenceSize && (content[0] != '`' || !content[run..].Contains('`'));

    /// <summary>Recognizes the closing fence of the current literal block.</summary>
    /// <param name="content">The nonindented line.</param>
    /// <param name="run">The possible fence length.</param>
    /// <param name="sign">The opening fence character.</param>
    /// <param name="length">The opening fence length.</param>
    /// <returns>Whether the literal block ends here.</returns>
    private static bool ClosesFence(ReadOnlySpan<char> content, int run, char sign, int length) => run >= length && content[0] == sign && content[run..].Trim().IsEmpty;

    /// <summary>Styles a block prefix and uses the shared inline parser for its content.</summary>
    /// <param name="text">The complete source.</param>
    /// <param name="styles">The exact source style map.</param>
    /// <param name="start">The line offset.</param>
    /// <param name="length">The line length.</param>
    /// <param name="indent">The leading spaces.</param>
    private static void ReadLine(string text, PromptFormat[] styles, int start, int length, int indent)
    {
        var line = text.AsSpan(start, length);
        var content = line[indent..];
        var heading = HeadingPrefix(content);
        var prefix = heading > 0 ? heading : ListPrefix(content);
        var block = heading > 0 ? PromptFormat.Heading | PromptFormat.Bold : PromptFormat.None;

        Array.Fill(styles, block, start, length);
        Array.Fill(styles, PromptFormat.Muted, start + indent, prefix);
        var first = start + indent + prefix;
        var source = text.Substring(first, length - indent - prefix);

        // Very long single lines stay editable without recursively parsing unbounded inline nesting.
        if (source.Length > MaxInlineLength)
        {
            return;
        }

        ReadInlines(source, styles, first, block);
    }

    /// <summary>Finds a heading's source marker.</summary>
    /// <param name="content">The line content.</param>
    /// <returns>The marker width, or zero.</returns>
    private static int HeadingPrefix(ReadOnlySpan<char> content)
    {
        var prefix = 0;
        while (prefix < content.Length && content[prefix] == '#')
        {
            prefix++;
        }

        return prefix is > 0 and <= MaxHeading && (prefix == content.Length || char.IsWhiteSpace(content[prefix])) ? prefix : 0;
    }

    /// <summary>Finds a list or quote's source marker.</summary>
    /// <param name="content">The line content.</param>
    /// <returns>The marker width, or zero.</returns>
    private static int ListPrefix(ReadOnlySpan<char> content) =>
        content.Length >= 2 && content[0] is '-' or '+' or '*' or '>' && char.IsWhiteSpace(content[1]) ? 1 : OrderedPrefix(content);

    /// <summary>Finds an ordered list's source marker.</summary>
    /// <param name="content">The line content.</param>
    /// <returns>The marker width, or zero.</returns>
    private static int OrderedPrefix(ReadOnlySpan<char> content)
    {
        var prefix = 0;
        while (prefix < content.Length && char.IsAsciiDigit(content[prefix]))
        {
            prefix++;
        }

        return prefix > 0 && prefix + 1 < content.Length && content[prefix] is '.' or ')' && char.IsWhiteSpace(content[prefix + 1]) ? prefix + 1 : 0;
    }

    /// <summary>Maps shared inline styles back to the exact source and mutes delimiters.</summary>
    /// <param name="source">The unmodified inline source.</param>
    /// <param name="styles">The source style map.</param>
    /// <param name="first">The original source offset.</param>
    /// <param name="block">The containing block's style.</param>
    private static void ReadInlines(string source, PromptFormat[] styles, int first, PromptFormat block)
    {
        var cursor = 0;
        foreach (var span in MarkdownInlines.Read(source))
        {
            if (span.Text.Length == 0)
            {
                continue;
            }

            var offset = source.IndexOf(span.Text, cursor, StringComparison.Ordinal);
            if (offset < 0)
            {
                return;
            }

            Array.Fill(styles, PromptFormat.Muted, first + cursor, offset - cursor);
            var format = block | (PromptFormat)(int)span.Style | (span.Link.Length > 0 ? PromptFormat.Link : PromptFormat.None);
            Array.Fill(styles, format, first + offset, span.Text.Length);
            cursor = offset + span.Text.Length;
        }

        Array.Fill(styles, PromptFormat.Muted, first + cursor, source.Length - cursor);
    }
}
