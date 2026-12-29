// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Applies Markdown shortcuts only to ordinary web addresses.</summary>
internal sealed partial class ComposerView
{
    /// <summary>Excludes arbitrary schemes, mixed prose, invalid URLs and embedded markup.</summary>
    /// <param name="url">Trimmed clipboard text.</param>
    /// <returns>Whether it can form a single Markdown link.</returns>
    private static bool IsWebAddress(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !uri.IsWellFormedOriginalString())
        {
            return false;
        }

        return !url.AsSpan().ContainsAny('<', '>', '`');
    }

    /// <summary>Interprets a single web address in the editing context, leaving all other text verbatim.</summary>
    /// <param name="composer">The active draft.</param>
    /// <param name="text">Clipboard or dropped text.</param>
    private void InsertText(ComposerViewModel composer, string text)
    {
        CloseMentions();
        if (PreviewPromptLink(composer, text))
        {
            return;
        }

        var url = text.Trim();
        if (!IsWebAddress(url) || IsLiteralPosition())
        {
            PromptBox.SelectedText = composer.TryAddText(text) ? string.Empty : text;
            return;
        }

        var label = PromptBox.SelectedText;
        if (string.IsNullOrEmpty(label) || label.AsSpan().ContainsAny('\n', '\r'))
        {
            PromptBox.SelectedText = $"<{url}>";
            return;
        }

        label = label.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("[", "\\[", StringComparison.Ordinal).Replace("]", "\\]", StringComparison.Ordinal);
        var target = url.Replace("(", "%28", StringComparison.Ordinal).Replace(")", "%29", StringComparison.Ordinal);
        PromptBox.SelectedText = $"[{label}]({target})";
    }

    /// <summary>Checks the insertion point in the existing draft for code or link syntax.</summary>
    /// <returns>Whether the raw URL is needed.</returns>
    private bool IsLiteralPosition()
    {
        var source = PromptBox.Text ?? string.Empty;
        var start = Math.Min(PromptBox.SelectionStart, PromptBox.SelectionEnd);
        var end = Math.Max(PromptBox.SelectionStart, PromptBox.SelectionEnd);
        var before = source.AsSpan(0, start);
        if (before.EndsWith("](") || before.EndsWith('<') || before.EndsWith('`'))
        {
            return true;
        }

        var probe = string.Concat(before, "x", source.AsSpan(end));
        var formats = PromptMarkdown.Read(probe);
        return start < formats.Length && (formats[start] & (PromptFormat.Code | PromptFormat.Muted | PromptFormat.Link)) != 0;
    }
}
