// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds what a text asks a person to do: a page to open and a command to run.</summary>
/// <param name="Page">The page, or <see langword="null"/> when the text names none.</param>
/// <param name="Command">The command, or an empty string when the text names none.</param>
internal sealed record Advice(Uri? Page, string Command)
{
    /// <summary>The longest command to offer.</summary>
    private const int MaxCommand = 200;

    /// <summary>The start of a page. Pages without encryption are not offered.</summary>
    private const string PageStart = "https://";

    /// <summary>Comes before a command that ends its line.</summary>
    private const string Before = "run: ";

    /// <summary>Comes before a command inside a sentence.</summary>
    private const string Inside = "run ";

    /// <summary>Comes after a command inside a sentence.</summary>
    private const string After = " in a terminal";

    /// <summary>Comes between a command and what to type into the program.</summary>
    private const string Then = ", then ";

    /// <summary>Finds the page and the command in a text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>What it asks for.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Advice Read(string text) => new(FindPage(text), FindCommand(text));

    /// <summary>Finds the first page.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The page, or <see langword="null"/>.</returns>
    private static Uri? FindPage(string text)
    {
        var start = text.IndexOf(PageStart, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        var end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }

        return Uri.TryCreate(text[start..end].TrimEnd('.', ',', ';', ':', ')', ']', '>', '"', '\''), UriKind.Absolute, out var page) ? page : null;
    }

    /// <summary>Finds the first command.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The command, or an empty string.</returns>
    private static string FindCommand(string text)
    {
        var start = text.IndexOf(Before, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            var line = text.AsSpan(start + Before.Length);
            var end = line.IndexOfAny('\r', '\n');
            line = end < 0 ? line : line[..end];
            var then = line.IndexOf(Then);
            return Check(then < 0 ? line : line[..then]);
        }

        var stop = text.IndexOf(After, StringComparison.OrdinalIgnoreCase);
        start = stop < 0 ? stop : text.LastIndexOf(Inside, stop, StringComparison.OrdinalIgnoreCase);
        return start < 0 ? string.Empty : Check(text.AsSpan(start + Inside.Length, Math.Max(0, stop - start - Inside.Length)));
    }

    /// <summary>Refuses a command that would do something else in a terminal than it seems to, because the text can come from another computer.</summary>
    /// <param name="command">The command.</param>
    /// <returns>The command, or an empty string.</returns>
    private static string Check(ReadOnlySpan<char> command)
    {
        command = command.Trim().TrimEnd('.');
        foreach (var rune in command.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return string.Empty;
            }
        }

        return command.Length > MaxCommand ? string.Empty : command.ToString();
    }
}
