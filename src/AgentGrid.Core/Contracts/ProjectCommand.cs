// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Asks a host to do something with a project folder.</summary>
/// <param name="Action">What to do.</param>
/// <param name="Folder">The folder on the host.</param>
internal sealed record ProjectCommand(ProjectAction Action, string Folder)
{
    /// <summary>Gets the reviewed repository and account.</summary>
    public ForgeTarget? Forge { get; init; }

    /// <summary>Gets the reviewed change and merge gates.</summary>
    public ForgeReview? Inspection { get; init; }

    /// <summary>Gets the branch publication preview.</summary>
    public ForgeDraft? Publication { get; init; }

    /// <summary>Gets the pinned source commit and branch for a comparison.</summary>
    public string ComparisonBase { get; init; } = string.Empty;

    /// <summary>Gets the candidate tree that the user reviewed.</summary>
    public string CandidateTree { get; init; } = string.Empty;

    /// <summary>Gets the branch, the address to clone from or the title of a pull request.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the commit message or the description of a pull request.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the branch a pull request should be merged into, or an empty string for the default branch.</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>Gets the files.</summary>
    public string[] Paths { get; init; } = [];

    /// <summary>Gets the number of the pull request.</summary>
    public int Number { get; init; }
}
