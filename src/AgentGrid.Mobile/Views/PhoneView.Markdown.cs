// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AgentGrid.Mobile.Views;

/// <summary>Formats task answers as selectable text.</summary>
internal sealed partial class PhoneView
{
    /// <summary>The maximum number of inline elements created for an answer.</summary>
    private const int MaxAnswerRuns = 512;

    /// <summary>Recognizes the supported, deliberately small Markdown subset.</summary>
    private static readonly Regex AnswerMarkdown = new(
        @"(?<fence>^```[^\r\n]*\r?\n(?<codeBlock>[\s\S]*?)^```[^\r\n]*(?=\r?$))|(?<heading>^#{1,6} [^\r\n]+)|"
        + @"\*\*(?<bold>[^*\r\n]+)\*\*|(?<!`)`(?<code>[^`\r\n]+)`(?!`)|\[(?<label>[^\]\r\n]+)\]\((?<url>[^)\r\n]+)\)",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    /// <summary>Formats a small subset of Markdown as selectable, inert text.</summary>
    /// <param name="target">The selectable answer control.</param>
    /// <param name="text">The original answer.</param>
    private static void FormatAnswer(SelectableTextBlock target, string text)
    {
        const int maxLength = 65_536;
        if (text.Length > maxLength)
        {
            SetPlainAnswer(target, text);
            return;
        }

        try
        {
            var inlines = ParseAnswer(text);
            if (inlines is null)
            {
                SetPlainAnswer(target, text);
                return;
            }

            target.Text = null;
            target.Inlines = inlines;
        }
        catch (RegexMatchTimeoutException)
        {
            SetPlainAnswer(target, text);
        }
    }

    /// <summary>Parses supported formatting, or returns null for plain or overly complex text.</summary>
    /// <param name="text">The answer to parse.</param>
    /// <returns>The formatted inlines, or null to retain the original text.</returns>
    private static InlineCollection? ParseAnswer(string text)
    {
        var inlines = new InlineCollection();
        var offset = 0;
        var runs = 0;
        var match = AnswerMarkdown.Match(text);
        if (!match.Success)
        {
            return null;
        }

        while (match.Success)
        {
            if (match.Index > offset)
            {
                inlines.Add(new Run(text[offset..match.Index]));
                runs++;
            }

            inlines.Add(CreateAnswerRun(match));
            runs++;
            if (runs >= MaxAnswerRuns)
            {
                return null;
            }

            offset = match.Index + match.Length;
            match = match.NextMatch();
        }

        if (offset < text.Length)
        {
            inlines.Add(new Run(text[offset..]));
        }

        return inlines;
    }

    /// <summary>Creates an inert inline for a recognized Markdown construct.</summary>
    /// <param name="match">The recognized construct.</param>
    /// <returns>The styled, selectable text.</returns>
    private static Run CreateAnswerRun(Match match)
    {
        var groups = match.Groups;
        if (groups["heading"].Success)
        {
            var heading = groups["heading"].Value;
            return new(heading[(heading.IndexOf(' ') + 1)..]) { FontWeight = FontWeight.Bold };
        }

        if (groups["bold"].Success)
        {
            return new(groups["bold"].Value) { FontWeight = FontWeight.Bold };
        }

        if (groups["code"].Success || groups["codeBlock"].Success)
        {
            var code = groups["code"].Success ? groups["code"].Value : groups["codeBlock"].Value;
            return new(code) { FontFamily = new("monospace") };
        }

        return new($"{groups["label"].Value} ({groups["url"].Value})");
    }

    /// <summary>Restores the unformatted answer in the control's text property.</summary>
    /// <param name="target">The selectable answer control.</param>
    /// <param name="text">The original answer.</param>
    private static void SetPlainAnswer(SelectableTextBlock target, string text)
    {
        target.Inlines = null;
        target.Text = text;
    }
}
