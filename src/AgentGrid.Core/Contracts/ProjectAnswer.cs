// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Answers a <see cref="ProjectCommand"/>.</summary>
internal sealed record ProjectAnswer
{
    /// <summary>Gets why the command failed, or an empty string.</summary>
    public string Problem { get; init; } = string.Empty;

    /// <summary>Gets the state of the folder after the command, or <see langword="null"/> when it is not a repository.</summary>
    public RepositoryState? State { get; init; }

    /// <summary>Gets the folder the answer is about, as the host writes it.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Gets the changes of a file, or the address of a new pull request.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the folders inside the folder.</summary>
    public FolderEntry[] Entries { get; init; } = [];

    /// <summary>Gets retained task turns.</summary>
    public TurnCheckpoint[] Checkpoints { get; init; } = [];

    /// <summary>Gets the open pull requests.</summary>
    public PullRequest[] PullRequests { get; init; } = [];
}
