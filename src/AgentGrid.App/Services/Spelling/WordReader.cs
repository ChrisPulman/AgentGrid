// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services;

/// <summary>Finds the words of a prompt that belong to a language. Names of files, addresses and code are left out.</summary>
internal static class WordReader
{
    /// <summary>The longest part of a text to look at. No language has longer words.</summary>
    private const int MaxLength = 64;

    /// <summary>The characters that only stand in names of files, addresses and code.</summary>
    private static readonly SearchValues<char> _codeMarks = SearchValues.Create("/\\@_`#$<>{}[]=+*|~^&%");

    /// <summary>Lists the words of a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Their places.</returns>
    internal static List<WordRange> Read(string text)
    {
        var words = new List<WordRange>();
        var isCode = false;
        var index = 0;
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            // Text between two of these marks is code, also when it has spaces.
            var part = text.AsSpan(start, index - start);
            var marks = part.Count('`');
            if (!isCode && marks == 0 && !IsCode(part))
            {
                Split(part, start, words);
            }

            isCode ^= (marks & 1) == 1;
        }

        return words;
    }

    /// <summary>Checks whether a part of a text is no word of a language.</summary>
    /// <param name="part">The part between two spaces.</param>
    /// <returns>Whether it is something else.</returns>
    private static bool IsCode(ReadOnlySpan<char> part)
    {
        if (part.Length > MaxLength || part.ContainsAny(_codeMarks) || part.ContainsAnyInRange('0', '9'))
        {
            return true;
        }

        // A dot or a colon inside is part of a name, and at the end it is part of the sentence.
        var inner = part.TrimEnd(".,:;!?)\"'");
        return inner.ContainsAny('.', ':') || inner.Contains("--", StringComparison.Ordinal) || inner.StartsWith('-');
    }

    /// <summary>Finds the words of a part.</summary>
    /// <param name="part">The part.</param>
    /// <param name="offset">Where it starts in the text.</param>
    /// <param name="words">Receives the words.</param>
    private static void Split(ReadOnlySpan<char> part, int offset, List<WordRange> words)
    {
        var index = 0;
        while (index < part.Length)
        {
            var start = index;
            while (index < part.Length && IsInside(part, start, index))
            {
                index++;
            }

            if (index - start > 1 && !IsName(part[start..index]))
            {
                words.Add(new(offset + start, index - start));
            }

            index += index == start ? 1 : 0;
        }
    }

    /// <summary>Checks whether a character belongs to a word. An apostrophe does between two letters.</summary>
    /// <param name="part">The text.</param>
    /// <param name="start">Where the word starts.</param>
    /// <param name="index">The character.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsInside(ReadOnlySpan<char> part, int start, int index) => char.IsLetter(part[index])
        || char.GetUnicodeCategory(part[index]) == System.Globalization.UnicodeCategory.NonSpacingMark
        || (part[index] is '\'' or '’' && index > start && index + 1 < part.Length && char.IsLetter(part[index + 1]));

    /// <summary>Checks whether a word is a short form or a name from a program, which have capital letters behind the first letter.</summary>
    /// <param name="word">The word.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsName(ReadOnlySpan<char> word)
    {
        foreach (var letter in word[1..])
        {
            if (char.IsUpper(letter))
            {
                return true;
            }
        }

        return false;
    }
}
