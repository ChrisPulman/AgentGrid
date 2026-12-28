// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>The durable link from an independent experiment to its source turn.</summary>
/// <param name="TaskId">The source turn.</param>
/// <param name="Title">The source conversation title.</param>
/// <param name="HostId">The host with the experimental worktree.</param>
/// <param name="SourceFolder">The source checkout.</param>
/// <param name="TargetFolder">The experimental checkout, or empty for shared files.</param>
/// <param name="Branch">The retained experimental branch.</param>
internal sealed record ConversationBranch(Guid TaskId, string Title, Guid HostId, string SourceFolder, string TargetFolder, string Branch)
{
    /// <summary>Gets the immutable public context inherited from the source turn.</summary>
    public string History { get; init; } = string.Empty;

    /// <summary>Gets the group of alternatives created by one comparison.</summary>
    public Guid ComparisonId { get; init; }

    /// <summary>Gets the original position of this result in the comparison.</summary>
    public int CandidateOrder { get; init; }

    /// <summary>Gets the original commit and branch required to approve this candidate.</summary>
    public string ComparisonBase { get; init; } = string.Empty;

    /// <summary>Gets the selected agent identity for this alternative.</summary>
    public string CandidateName { get; init; } = string.Empty;
}
