// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Names what a master can do with a project folder on a host.</summary>
internal enum ProjectAction
{
    /// <summary>Reads the branch, the changes and the conflicts.</summary>
    Read = 0,

    /// <summary>Lists the folders inside a folder, so that the user can pick one.</summary>
    Browse = 1,

    /// <summary>Clones a repository into a folder.</summary>
    Clone = 2,

    /// <summary>Makes a folder a repository.</summary>
    Create = 3,

    /// <summary>Shows the changes of one file.</summary>
    ShowChanges = 4,

    /// <summary>Commits the chosen files.</summary>
    Commit = 5,

    /// <summary>Gets news from the remote without changing files.</summary>
    Fetch = 6,

    /// <summary>Brings the current branch up to date.</summary>
    Pull = 7,

    /// <summary>Sends the current branch to the remote.</summary>
    Push = 8,

    /// <summary>Switches to a branch.</summary>
    Switch = 9,

    /// <summary>Creates a branch and switches to it.</summary>
    CreateBranch = 10,

    /// <summary>Merges a branch into the current one.</summary>
    Merge = 11,

    /// <summary>Completes a merge after its conflicts are solved.</summary>
    FinishMerge = 12,

    /// <summary>Goes back to the state before a merge.</summary>
    AbortMerge = 13,

    /// <summary>Solves a conflict with the version of the current branch.</summary>
    TakeOurs = 14,

    /// <summary>Solves a conflict with the version of the other branch.</summary>
    TakeTheirs = 15,

    /// <summary>Marks conflicts as solved with the files as they are now.</summary>
    MarkSolved = 16,

    /// <summary>Undoes the changes of the chosen files. A copy is kept in the repository.</summary>
    Discard = 17,

    /// <summary>Lists the open pull requests.</summary>
    ListPullRequests = 18,

    /// <summary>Opens a pull request for the current branch.</summary>
    CreatePullRequest = 19,

    /// <summary>Switches to the branch of a pull request.</summary>
    CheckOutPullRequest = 20,

    /// <summary>Merges a pull request.</summary>
    MergePullRequest = 21,

    /// <summary>Finds project files that can be referenced from a prompt.</summary>
    SearchReferences = 22,

    /// <summary>Reads a project file for a prompt reference preview.</summary>
    ReadReference = 23,

    /// <summary>Lists retained task turns.</summary>
    ListCheckpoints = 60,

    /// <summary>Checks selected files before a turn restore.</summary>
    PreviewCheckpoint = 61,

    /// <summary>Restores confirmed files of a turn.</summary>
    RestoreCheckpoint = 62,

    /// <summary>Creates an isolated experimental worktree from HEAD.</summary>
    CreateWorktree = 70,

    /// <summary>Removes an unchanged experimental worktree without deleting its branch.</summary>
    RemoveWorktree = 71,

    /// <summary>Captures a clean source branch and revision for a comparison.</summary>
    PrepareComparison = 72,

    /// <summary>Starts an independent candidate at the pinned source revision.</summary>
    CreateCandidate = 73,

    /// <summary>Reviews the complete candidate against its starting revision.</summary>
    PreviewCandidate = 74,

    /// <summary>Stages the reviewed candidate in the unchanged source checkout.</summary>
    ApplyCandidate = 75,

    /// <summary>Lists open changes on the selected forge.</summary>
    ForgeList = 80,

    /// <summary>Reads the live review, checks and discussions.</summary>
    ForgeRead = 81,

    /// <summary>Generates an editable change proposal.</summary>
    ForgeGenerate = 82,

    /// <summary>Pushes the reviewed branch and opens the change.</summary>
    ForgePublish = 83,

    /// <summary>Checks out the inspected branch.</summary>
    ForgeCheckout = 84,

    /// <summary>Merges after rechecking the account and inspected state.</summary>
    ForgeMerge = 85,
}
