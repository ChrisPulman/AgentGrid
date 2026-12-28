// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>A user-stashed draft with private copies of its files.</summary>
/// <param name="Id">The local draft identity.</param>
/// <param name="Created">The creation time.</param>
/// <param name="Prompt">The reviewed prompt and references.</param>
/// <param name="Files">The private file names.</param>
/// <param name="IsGoal">Whether to continue toward a goal.</param>
/// <param name="Budget">The optional limits.</param>
internal sealed record ComposerDraft(Guid Id, DateTimeOffset Created, string Prompt, string[] Files, bool IsGoal, TaskBudget? Budget)
{
    /// <summary>The displayed title limit.</summary>
    private const int TitleLimit = 80;

    /// <summary>Gets whether to treat a slash prompt as ordinary text. Legacy drafts default to text.</summary>
    public bool AsText { get; init; } = true;

    /// <summary>Gets a short description.</summary>
    public string Title => Prompt.Length switch { > TitleLimit => $"{Prompt[..TitleLimit]}…", > 0 => Prompt, _ => "Attached files" };
}
