// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>A selectable source turn.</summary>
/// <param name="TaskId">The request identifier.</param>
/// <param name="Prompt">The visible request.</param>
internal sealed record BranchTurn(Guid TaskId, string Prompt)
{
    /// <summary>The maximum visible prompt length.</summary>
    private const int TitleLength = 80;

    /// <inheritdoc/>
    public override string ToString() => Prompt.Length <= TitleLength ? Prompt : $"{Prompt.AsSpan(0, TitleLength)}…";
}
