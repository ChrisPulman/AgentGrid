// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is one question to the user as an orchestrator writes it.</summary>
/// <param name="Title">A few words that name the decision.</param>
/// <param name="Question">The question.</param>
/// <param name="Multiple">Whether several options can be chosen.</param>
/// <param name="Options">The answers to choose from.</param>
internal sealed record PlannedQuestion(
    string? Title,
    string? Question,
    bool Multiple,
    PlannedOption[]? Options);
