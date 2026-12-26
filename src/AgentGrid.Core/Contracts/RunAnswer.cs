// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is what the user says to a question of an agent.</summary>
/// <param name="IsAllowed">Whether the agent may go on, or gets its answers.</param>
/// <param name="Texts">One answer for each question, in the same order. An older master sends none.</param>
internal readonly record struct RunAnswer(bool IsAllowed, string[] Texts)
{
    /// <summary>Gets the answer of somebody who does not want it.</summary>
    public static RunAnswer Declined { get; } = new(IsAllowed: false, []);

    /// <summary>Gets the answer to one of the questions.</summary>
    /// <param name="index">The place of the question.</param>
    /// <returns>The answer, or an empty string when there is none.</returns>
    internal string GetText(int index) => Texts is { } texts && index < texts.Length ? texts[index] : string.Empty;
}
