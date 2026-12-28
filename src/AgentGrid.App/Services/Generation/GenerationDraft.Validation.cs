// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text.RegularExpressions;

namespace AgentGrid.App.Services.Generation;

/// <summary>Validates editable generated results before they can be applied.</summary>
internal static partial class GenerationDraft
{
    /// <summary>Characters excluded from single-line titles.</summary>
    private static readonly SearchValues<char> TitleSeparators = SearchValues.Create("\r\n\t");

    /// <summary>A bounded cached Conventional Commit title matcher.</summary>
    private static readonly Regex CommitTitle = new(@"^[a-z]+(?:\([a-zA-Z0-9._/-]+\))?!?: \S.*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Checks a result without repairing or applying it.</summary>
    /// <param name="purpose">The requested draft.</param>
    /// <param name="output">The result to check.</param>
    /// <returns>An empty string on success, otherwise an actionable message.</returns>
    internal static string Validate(GenerationPurpose purpose, string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return "Enter a nonempty result before applying it.";
        }

        if (output.Length > TextLimit)
        {
            return "Shorten the result to 12,000 characters or fewer.";
        }

        foreach (var character in output)
        {
            if (char.IsControl(character) && character is not ('\r' or '\n' or '\t'))
            {
                return "Remove control characters from the result.";
            }
        }

        return purpose switch
        {
            GenerationPurpose.Title => ValidateTitle(output),
            GenerationPurpose.Branch => ValidateBranch(output),
            GenerationPurpose.PullRequest => ValidatePullRequest(output),
            GenerationPurpose.Cleanup => string.Empty,
            _ => "Choose a supported generation purpose.",
        };
    }

    /// <summary>Checks a plain task title.</summary>
    /// <param name="text">The title.</param>
    /// <returns>A validation error or an empty string.</returns>
    private static string ValidateTitle(string text)
    {
        if (text.Length > TitleLimit || text.AsSpan().IndexOfAny(TitleSeparators) >= 0)
        {
            return "Use one title line of 80 characters or fewer.";
        }

        return text == text.Trim() ? string.Empty : "Remove surrounding whitespace from the title.";
    }

    /// <summary>Checks a conservative subset of valid Git branch names.</summary>
    /// <param name="text">The branch name.</param>
    /// <returns>A validation error or an empty string.</returns>
    private static string ValidateBranch(string text)
    {
        const string error = "Use a branch of at most 100 characters with lowercase ASCII letters, digits, hyphens and slashes; start each segment with a letter or digit.";
        if (text.Length > BranchLimit)
        {
            return error;
        }

        foreach (var segment in text.Split('/'))
        {
            if (!IsBranchSegment(segment))
            {
                return error;
            }
        }

        return string.Empty;
    }

    /// <summary>Checks a single conservative branch segment.</summary>
    /// <param name="segment">The segment to validate.</param>
    /// <returns>Whether the segment is safe.</returns>
    private static bool IsBranchSegment(string segment)
    {
        if (segment.Length == 0 || !char.IsAsciiLetterOrDigit(segment[0]) || segment[^1] == '-')
        {
            return false;
        }

        foreach (var character in segment)
        {
            if (character is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks a Conventional Commit title followed by a nonempty PR body.</summary>
    /// <param name="text">The title and body.</param>
    /// <returns>A validation error or an empty string.</returns>
    private static string ValidatePullRequest(string text)
    {
        var lineEnd = text.IndexOf('\n');
        if (lineEnd < 0 || string.IsNullOrWhiteSpace(text[(lineEnd + 1)..]))
        {
            return "Put a Conventional Commit title on the first line and a nonempty body below it.";
        }

        var title = text[..lineEnd].TrimEnd('\r');
        if (ValidateTitle(title).Length > 0)
        {
            return "Use a PR title of 80 characters or fewer on its own first line.";
        }

        return CommitTitle.IsMatch(title)
            ? string.Empty
            : "Start the PR title with a Conventional Commit prefix, for example feat: add task drafts.";
    }
}
