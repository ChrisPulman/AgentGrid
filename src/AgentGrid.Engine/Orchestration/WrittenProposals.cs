// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.RegularExpressions;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Finds what an agent wants to do unless the user objects. The user decides that on a card as well.</summary>
internal static partial class WrittenProposals
{
    /// <summary>The words that leave a decision to the user without a question.</summary>
    private static readonly string[] _phrases =
    [
        "unless you object", "unless you disagree", "unless you say otherwise", "unless you tell me otherwise", "unless you prefer", "unless you want",
        "if you don't object", "if you do not object", "if you have no objection",
    ];

    /// <summary>Gets the pattern of a decision with a name and an explanation.</summary>
    [GeneratedRegex(@"\b([A-Z]{1,3}-?\d{1,3})\s*\(([^()]+)\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Decision { get; }

    /// <summary>Reads all proposals.</summary>
    /// <param name="lines">The lines that the agent has written.</param>
    /// <returns>A question for each decision.</returns>
    internal static List<AgentQuestion> Read(string[] lines)
    {
        var questions = new List<AgentQuestion>();
        var isCode = false;
        foreach (var line in lines)
        {
            isCode ^= line.StartsWith("```", StringComparison.Ordinal);

            // Some agents write the apostrophe of a printed text.
            var text = line.Replace('\u2019', '\'').Replace("**", string.Empty, StringComparison.Ordinal);
            if (!isCode && Array.Exists(_phrases, phrase => text.Contains(phrase, StringComparison.OrdinalIgnoreCase)))
            {
                Split(text, questions);
            }
        }

        return questions;
    }

    /// <summary>Makes a card for each decision that has a name, such as D1 (what it is), or one for the whole text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="questions">Takes the cards.</param>
    private static void Split(string text, List<AgentQuestion> questions)
    {
        var parts = Decision.Matches(text);
        if (parts.Count == 0)
        {
            questions.Add(Create(string.Empty, text, "Go on as the agent proposes."));
            return;
        }

        for (var index = 0; index < parts.Count; index++)
        {
            var part = parts[index];
            var proposal = part.Groups[2].Value;
            questions.Add(Create(part.Groups[1].Value, $"Do you agree to this? {proposal}", proposal));
        }
    }

    /// <summary>Creates a card.</summary>
    /// <param name="title">The name of the decision.</param>
    /// <param name="text">The text.</param>
    /// <param name="proposal">What the agent wants to do.</param>
    /// <returns>The question.</returns>
    private static AgentQuestion Create(string title, string text, string proposal) =>
        new(title, text, IsMultiple: false, [new(WrittenQuestions.Recommended, proposal), new("No", "The agent must not do this.")]);
}
