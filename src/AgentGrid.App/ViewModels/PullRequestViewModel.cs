// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a pull request.</summary>
/// <param name="Request">The pull request.</param>
/// <param name="Project">The project it belongs to.</param>
internal sealed record PullRequestViewModel(PullRequest Request, ProjectViewModel Project)
{
    /// <summary>Gets the title.</summary>
    public string Title => Request.Title;

    /// <summary>Gets the number, the branches and the state.</summary>
    public string Detail
    {
        get
        {
            var state = Request switch
            {
                { HasConflicts: true } => "conflicts",
                { IsDraft: true } => "draft",
                { Checks: CheckState.Failed } => "checks failed",
                { Checks: CheckState.Pending } => "checks running",
                { Checks: CheckState.Passed } => "checks passed",
                _ => "no checks",
            };
            return $"#{Request.Number} {Request.Branch} into {Request.Target}, {state}";
        }
    }

    /// <summary>Gets the color of the state.</summary>
    public Tone Tone => Request switch
    {
        { HasConflicts: true } => Tone.Warning,
        { Checks: CheckState.Failed } => Tone.Bad,
        { Checks: CheckState.Pending } => Tone.Busy,
        { Checks: CheckState.Passed } => Tone.Good,
        _ => Tone.Idle,
    };

    /// <summary>Switches to its branch.</summary>
    /// <returns>A task that ends when it is the current one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CheckOutAsync() => Project.CheckOutAsync(Request);

    /// <summary>Merges it.</summary>
    /// <returns>A task that ends when it is merged.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MergeAsync() => Project.MergeRequestAsync(Request);
}
