// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AgentGrid.Engine.Projects;

/// <summary>Rejects identity claims in managed commit and change request text.</summary>
internal static class GitAttribution
{
    /// <summary>Matches identity trailers, including unverifiable DCO signoffs.</summary>
    private static readonly Regex _trailers = new(
        @"(?:^|[\r\n])\s*(?:[-*>#]\s*)*(?:co[\s-]*authored[\s-]*by|co[\s-]*author|author|authored[\s-]*by|committer|committed[\s-]*by|"
        + @"signed[\s-]*off[\s-]*by|reviewed[\s-]*by|acked[\s-]*by|tested[\s-]*by|assisted[\s-]*by|generated[\s-]*by|suggested[\s-]*by|helped[\s-]*by|original[\s-]*author)\s*[:=]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Matches provider credits without rejecting provider engineering descriptions.</summary>
    private static readonly Regex _providers = new(
        @"\b(?:generated|authored|written|created|produced|assisted|powered|developed|implemented|coauthored|co-authored)\s+(?:by|with|using)\s+(?:the\s+)?"
        + @"(?:[\p{P}\p{S}]\s*)*(?:openai|anthropic|claude|chatgpt|gpt(?:-?\d)?|codex|copilot|github\s+copilot|gemini|google\s+gemini|deepseek|cursor|windsurf|aider|agentgrid)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Allows an exact certification of the verified identity in a commit message.</summary>
    /// <param name="text">Full commit message.</param>
    /// <param name="account">Verified publication identity.</param>
    internal static void ValidateCommit(string text, GitAccount account)
    {
        var expected = $"Signed-off-by: {account.Name} <{account.Email}>";
        var remaining = new StringBuilder(text.Length);
        foreach (var line in text.AsSpan().EnumerateLines())
        {
            if (!line.SequenceEqual(expected))
            {
                _ = remaining.Append(line).AppendLine();
            }
        }

        Validate(remaining.ToString());
    }

    /// <summary>Rejects extra authors, unverifiable attribution trailers and provider credits.</summary>
    /// <param name="text">The complete message or publication text.</param>
    /// <exception cref="InvalidOperationException">The text contains an attribution claim.</exception>
    internal static void Validate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Normalize(NormalizationForm.FormKC);
        var visible = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (char.GetUnicodeCategory(character) == UnicodeCategory.Format)
            {
                continue;
            }

            // Invariant globalization can leave full-width ASCII unchanged after FormKC.
            const int offset = 0xfee0;
            _ = visible.Append(character is >= '\uff01' and <= '\uff5e' ? (char)(character - offset) : character);
        }

        normalized = visible.ToString();
        if (_trailers.IsMatch(normalized) || _providers.IsMatch(normalized)
            || normalized.Contains("claude.ai/code/session", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("chatgpt.com/codex/tasks/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Remove provider credits, coauthors and attribution trailers from the message before publishing.");
        }
    }
}
