// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Finds out from an answer whether a goal is reached.</summary>
internal static class GoalReport
{
    /// <summary>The line that says that the goal is reached.</summary>
    internal const string Reached = "Goal reached";

    /// <summary>The start of the line that says what only the user can decide.</summary>
    internal const string Blocked = "Goal blocked:";

    /// <summary>Reads the last lines of an answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="question">What the user has to decide, or an empty string.</param>
    /// <returns>Whether the goal is reached.</returns>
    internal static bool IsReached(string answer, out string question)
    {
        question = string.Empty;
        var start = answer.LastIndexOf(Blocked, StringComparison.OrdinalIgnoreCase);
        var end = answer.LastIndexOf(Reached, StringComparison.OrdinalIgnoreCase);
        if (end > start)
        {
            // It must be a line of its own. An agent can also write that the goal reached a certain point, or that it is not reached.
            return IsLine(answer, end);
        }

        question = start >= 0 && IsLineStart(answer, start) ? answer[(start + Blocked.Length)..].Trim(['*', ' ', '\r', '\n']) : string.Empty;
        return false;
    }

    /// <summary>Checks whether the words are all of their line, apart from marks.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="start">Where the words are.</param>
    /// <returns>Whether they are.</returns>
    private static bool IsLine(string answer, int start)
    {
        var rest = answer.AsSpan(start + Reached.Length);
        var end = rest.IndexOf('\n');
        return IsLineStart(answer, start) && (end < 0 ? rest : rest[..end]).Trim("*_.! \r").IsEmpty;
    }

    /// <summary>Checks whether nothing but marks is before a word on its line.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="start">Where the word is.</param>
    /// <returns>Whether that is so.</returns>
    private static bool IsLineStart(string answer, int start)
    {
        var line = answer.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        return line >= start || answer.AsSpan(line, start - line).Trim("*_#> ").IsEmpty;
    }
}
