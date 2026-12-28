// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Finds mathematical delimiters outside Markdown code spans and fences.</summary>
internal static class MathDocument
{
    /// <summary>The length of a paired delimiter.</summary>
    private const int PairLength = 2;

    /// <summary>The shortest code fence.</summary>
    private const int FenceLength = 3;

    /// <summary>The escape scanning budget.</summary>
    private const int EscapeLimit = 64;

    /// <summary>Reads bounded input, preserving every original character.</summary>
    /// <param name="source">The document.</param>
    /// <returns>The fragments.</returns>
    internal static IReadOnlyList<MathFragment> Read(string source)
    {
        var result = new List<MathFragment>();
        if (source.Length > 100_000)
        {
            return [new(source, null, false)];
        }

        var start = 0;
        var position = 0;
        while (position < source.Length && result.Count < 256)
        {
            if (IsCodeMarker(source[position]))
            {
                position = SkipCode(source, position);
                continue;
            }

            var delimiter = Opening(source, position);
            if (delimiter.Length == 0)
            {
                position++;
                continue;
            }

            var closing = Closing(delimiter);
            var end = FindEnd(source, position + delimiter.Length, closing);
            if (end < 0)
            {
                position += delimiter.Length;
                continue;
            }

            if (position > start)
            {
                result.Add(new(source[start..position], null, false));
            }

            var after = end + closing.Length;
            result.Add(new(source[position..after], source[(position + delimiter.Length)..end], IsDisplay(delimiter)));
            position = after;
            start = after;
        }

        if (start < source.Length)
        {
            result.Add(new(source[start..], null, false));
        }

        return result;
    }

    /// <summary>Finds a nonescaped delimiter within an expression budget.</summary>
    /// <param name="source">The document.</param>
    /// <param name="start">The first expression character.</param>
    /// <param name="delimiter">The delimiter.</param>
    /// <returns>The delimiter position or minus one.</returns>
    private static int FindEnd(string source, int start, string delimiter)
    {
        var limit = Math.Min(source.Length - delimiter.Length, start + MathParser.MaximumLength);
        for (var index = start; index <= limit; index++)
        {
            if (source.AsSpan(index).StartsWith(delimiter, StringComparison.Ordinal) && !IsEscaped(source, index))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Recognizes an opening delimiter.</summary>
    /// <param name="source">The document.</param>
    /// <param name="position">The position.</param>
    /// <returns>The delimiter or an empty string.</returns>
    private static string Opening(string source, int position)
    {
        if (IsEscaped(source, position))
        {
            return string.Empty;
        }

        var rest = source.AsSpan(position);
        if (rest.StartsWith("$$", StringComparison.Ordinal))
        {
            return "$$";
        }

        if (rest.StartsWith(@"\(", StringComparison.Ordinal) || rest.StartsWith(@"\[", StringComparison.Ordinal))
        {
            return source[position..(position + PairLength)];
        }

        return source[position] == '$' ? "$" : string.Empty;
    }

    /// <summary>Checks odd slash escaping.</summary>
    /// <param name="source">The document.</param>
    /// <param name="position">The position.</param>
    /// <returns>Whether the character is escaped.</returns>
    private static bool IsEscaped(string source, int position)
    {
        var count = 0;
        position--;
        while (position >= 0 && source[position] == '\\' && count < EscapeLimit)
        {
            count++;
            position--;
        }

        return count == EscapeLimit || count % PairLength != 0;
    }

    /// <summary>Skips matching Markdown backtick runs or fenced code.</summary>
    /// <param name="source">The document.</param>
    /// <param name="position">The opening marker.</param>
    /// <returns>The first character after the code.</returns>
    private static int SkipCode(string source, int position)
    {
        var end = position + 1;
        while (end < source.Length && source[end] == source[position])
        {
            end++;
        }

        var marker = source[position..end];
        if (source[position] == '~' && marker.Length < FenceLength)
        {
            return end;
        }

        var closing = source.IndexOf(marker, end, StringComparison.Ordinal);
        return closing < 0 ? source.Length : closing + marker.Length;
    }

    /// <summary>Checks a possible code marker.</summary>
    /// <param name="character">The character.</param>
    /// <returns>Whether it starts code.</returns>
    private static bool IsCodeMarker(char character) => character is '`' or '~';

    /// <summary>Checks a display delimiter.</summary>
    /// <param name="delimiter">The delimiter.</param>
    /// <returns>Whether it is display math.</returns>
    private static bool IsDisplay(string delimiter) => delimiter is "$$" or @"\[";

    /// <summary>Gets the matching closing delimiter.</summary>
    /// <param name="delimiter">The opening delimiter.</param>
    /// <returns>The closing delimiter.</returns>
    private static string Closing(string delimiter) => delimiter switch { @"\(" => @"\)", @"\[" => @"\]", _ => delimiter };
}
