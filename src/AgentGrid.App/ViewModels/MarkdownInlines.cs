// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;

namespace AgentGrid.App.ViewModels;

/// <summary>Finds bold words, code and links inside of a paragraph.</summary>
/// <param name="text">The paragraph.</param>
internal sealed class MarkdownInlines(string text)
{
    /// <summary>The number of signs around bold or crossed out text.</summary>
    private const int Double = 2;

    /// <summary>The number of signs around bold and italic text.</summary>
    private const int Triple = 3;

    /// <summary>The characters that can start something.</summary>
    private static readonly SearchValues<char> _signs = SearchValues.Create("\\`*_~[!<h");

    /// <summary>The characters that end an address.</summary>
    private static readonly SearchValues<char> _addressEnds = SearchValues.Create(" \t\n<>\"`");

    /// <summary>What has been found.</summary>
    private readonly List<MarkdownSpan> _spans = [];

    /// <summary>Reads a paragraph.</summary>
    /// <param name="text">The paragraph.</param>
    /// <returns>Its pieces.</returns>
    internal static List<MarkdownSpan> Read(string text)
    {
        var reader = new MarkdownInlines(text);
        reader.Read(0, text.Length, MarkdownStyle.None);
        return reader._spans;
    }

    /// <summary>Checks whether an address is one of the web. Nothing else can be opened from an answer.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsWeb(ReadOnlySpan<char> address) =>
        address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a piece.</summary>
    /// <param name="start">Its start.</param>
    /// <param name="end">Its end.</param>
    /// <param name="style">How the text around it looks.</param>
    private void Read(int start, int end, MarkdownStyle style)
    {
        var plain = start;
        var index = start;
        while (index < end)
        {
            var offset = text.AsSpan(index, end - index).IndexOfAny(_signs);
            if (offset < 0)
            {
                break;
            }

            index += offset;
            var count = _spans.Count;
            var next = ReadSign(index, end, style);
            if (next == index)
            {
                index++;
                continue;
            }

            // The text before comes first.
            if (index > plain)
            {
                _spans.Insert(count, new(text[plain..index], style));
            }

            (index, plain) = (next, next);
        }

        Add(plain, end, style);
    }

    /// <summary>Reads what starts with a sign.</summary>
    /// <param name="start">The sign.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on, or the start when the sign has no meaning.</returns>
    private int ReadSign(int start, int end, MarkdownStyle style) => text[start] switch
    {
        '\\' => ReadEscape(start, end, style),
        '`' => ReadCode(start, end, style),
        '*' or '_' or '~' => ReadMark(start, end, style),
        '[' => ReadLink(start, start, end, style),
        '!' when start + 1 < end && text[start + 1] == '[' => ReadLink(start, start + 1, end, style),
        '<' or 'h' => ReadAddress(start, end, style),
        _ => start,
    };

    /// <summary>Reads a sign that is meant as it is.</summary>
    /// <param name="start">The backslash.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on.</returns>
    private int ReadEscape(int start, int end, MarkdownStyle style)
    {
        // Folders of Windows keep their backslashes.
        if (start + 1 >= end || !"\\`*_~[]()#<>!|".Contains(text[start + 1], StringComparison.Ordinal))
        {
            return start;
        }

        Add(start + 1, start + Double, style);
        return start + Double;
    }

    /// <summary>Reads code. It ends with as many signs as it starts with.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on.</returns>
    private int ReadCode(int start, int end, MarkdownStyle style)
    {
        var count = Count(start, end);
        var close = FindRun(start + count, end, count);
        if (close < 0)
        {
            return start;
        }

        var code = text[(start + count)..close];
        _spans.Add(new(count > 1 ? code.Trim() : code, style | MarkdownStyle.Code));
        return close + count;
    }

    /// <summary>Reads bold, italic or crossed out text.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on.</returns>
    private int ReadMark(int start, int end, MarkdownStyle style)
    {
        var count = Count(start, end);
        var added = (text[start], count) switch
        {
            ('~', Double) => MarkdownStyle.Strike,
            ('*' or '_', 1) => MarkdownStyle.Italic,
            ('*' or '_', Double) => MarkdownStyle.Bold,
            ('*' or '_', Triple) => MarkdownStyle.Bold | MarkdownStyle.Italic,
            _ => MarkdownStyle.None,
        };
        var close = added == MarkdownStyle.None || !CanOpen(start, start + count, end) ? -1 : FindClose(start + count, end, count);
        if (close < 0)
        {
            return start;
        }

        Read(start + count, close, style | added);
        return close + count;
    }

    /// <summary>Skips escaped brackets in labels while respecting escaped backslashes.</summary>
    /// <param name="open">Opening bracket.</param>
    /// <param name="end">Exclusive span end.</param>
    /// <returns>The closing label bracket, or minus one.</returns>
    private int FindLabelEnd(int open, int end)
    {
        for (var index = open + 1; index + 1 < end; index++)
        {
            if (text[index] == '\\')
            {
                index++;
            }
            else if (text[index] == ']' && text[index + 1] == '(')
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Reads a link or a picture, which is shown as a link.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="open">The bracket.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on.</returns>
    private int ReadLink(int start, int open, int end, MarkdownStyle style)
    {
        var middle = FindLabelEnd(open, end);
        var close = middle < 0 ? -1 : FindBracket(middle + 1, end);
        if (close < 0)
        {
            return start;
        }

        var address = text.AsSpan(middle + Double, close - middle - Double).Trim();
        var space = address.IndexOf(' ');
        address = (space < 0 ? address : address[..space]).Trim("<>");
        var link = IsWeb(address) ? address.ToString() : string.Empty;
        var first = _spans.Count;
        Read(open + 1, middle, style);
        for (var index = first; index < _spans.Count; index++)
        {
            _spans[index] = _spans[index] with { Link = link };
        }

        return close + 1;
    }

    /// <summary>Reads an address without a text.</summary>
    /// <param name="start">Its start.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="style">How the text around it looks.</param>
    /// <returns>Where the text goes on.</returns>
    private int ReadAddress(int start, int end, MarkdownStyle style)
    {
        var isMarked = text[start] == '<';
        var first = isMarked ? start + 1 : start;
        var address = text.AsSpan(first, end - first);
        if (!IsWeb(address) || (!isMarked && start > 0 && char.IsLetterOrDigit(text[start - 1])))
        {
            return start;
        }

        var stop = address.IndexOfAny(_addressEnds);
        address = stop < 0 ? address : address[..stop];
        if (isMarked)
        {
            _spans.Add(new(address.ToString(), style, address.ToString()));
            return Math.Min(first + address.Length + 1, end);
        }

        address = address.TrimEnd(".,;:!?*_'");
        address = address.Contains('(') ? address : address.TrimEnd(')');
        _spans.Add(new(address.ToString(), style, address.ToString()));
        return start + address.Length;
    }

    /// <summary>Counts equal signs.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="end">The end of the piece.</param>
    /// <returns>Their number.</returns>
    private int Count(int start, int end)
    {
        var count = text.AsSpan(start, end - start).IndexOfAnyExcept(text[start]);
        return count < 0 ? end - start : count;
    }

    /// <summary>Finds the signs that end code.</summary>
    /// <param name="start">Where to begin.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="length">The number of signs.</param>
    /// <returns>The place, or -1.</returns>
    private int FindRun(int start, int end, int length)
    {
        while (start < end && text.IndexOf('`', start, end - start) is >= 0 and var place)
        {
            var count = Count(place, end);
            if (count == length)
            {
                return place;
            }

            start = place + count;
        }

        return -1;
    }

    /// <summary>Finds the end of an address in brackets, which can have brackets itself.</summary>
    /// <param name="start">The first bracket.</param>
    /// <param name="end">The end of the piece.</param>
    /// <returns>The place, or -1.</returns>
    private int FindBracket(int start, int end)
    {
        var depth = 0;
        for (var index = start; index < end; index++)
        {
            depth += text[index] switch
            {
                '(' => 1,
                ')' => -1,
                _ => 0,
            };
            if (depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Checks whether signs can start a style. A name such as max_size and a sum such as 2 * 3 stay as they are.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="next">The character after the signs.</param>
    /// <param name="end">The end of the piece.</param>
    /// <returns>Whether they can.</returns>
    private bool CanOpen(int start, int next, int end) =>
        next < end && !char.IsWhiteSpace(text[next]) && (text[start] != '_' || start == 0 || !char.IsLetterOrDigit(text[start - 1]));

    /// <summary>Finds the signs that end a style.</summary>
    /// <param name="start">Where to begin.</param>
    /// <param name="end">The end of the piece.</param>
    /// <param name="length">The number of signs.</param>
    /// <returns>The place, or -1.</returns>
    private int FindClose(int start, int end, int length)
    {
        var sign = text[start - 1];
        var index = start;
        while (index < end)
        {
            var count = text[index] == sign || text[index] == '`' ? Count(index, end) : 1;
            if (text[index] == '`')
            {
                // Signs inside of code have no meaning.
                var close = FindRun(index + count, end, count);
                index = close < 0 ? index + count : close + count;
                continue;
            }

            if (text[index] == sign && CanClose(index, index + count, count, length))
            {
                // Of three signs, the last ones end what started first.
                return index + count - length;
            }

            index += count;
        }

        return -1;
    }

    /// <summary>Checks whether signs can end a style.</summary>
    /// <param name="start">The first sign.</param>
    /// <param name="next">The place after the last one.</param>
    /// <param name="count">Their number.</param>
    /// <param name="length">The number that is needed.</param>
    /// <returns>Whether they can.</returns>
    private bool CanClose(int start, int next, int count, int length) =>
        (count == length || count == Triple)
        && !char.IsWhiteSpace(text[start - 1])
        && (text[start] != '_' || next >= text.Length || !char.IsLetterOrDigit(text[next]));

    /// <summary>Adds text without marks.</summary>
    /// <param name="start">Its start.</param>
    /// <param name="end">Its end.</param>
    /// <param name="style">How it looks.</param>
    private void Add(int start, int end, MarkdownStyle style)
    {
        if (end > start)
        {
            _spans.Add(new(text[start..end], style));
        }
    }
}
