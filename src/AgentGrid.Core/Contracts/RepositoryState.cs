// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a Git repository as the user sees it.</summary>
/// <param name="Branch">The current branch, or a commit when no branch is checked out.</param>
/// <param name="Remote">The address of the remote, or an empty string.</param>
/// <param name="HasUpstream">Whether the remote knows the branch.</param>
/// <param name="Ahead">The commits the remote does not have.</param>
/// <param name="Behind">The commits only the remote has.</param>
/// <param name="Merging">What is being merged, or an empty string.</param>
/// <param name="Files">The changed files.</param>
/// <param name="Branches">The branches, local ones first.</param>
internal sealed record RepositoryState(
    string Branch,
    string Remote,
    bool HasUpstream,
    int Ahead,
    int Behind,
    string Merging,
    ChangedFile[] Files,
    string[] Branches)
{
    /// <summary>Gets the exact checked-out commit, including for a detached HEAD.</summary>
    public string HeadCommit { get; init; } = string.Empty;

    /// <summary>Gets the native repository root resolved on the host.</summary>
    public string Root { get; init; } = string.Empty;
}
