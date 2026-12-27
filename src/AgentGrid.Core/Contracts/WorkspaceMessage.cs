// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Moves a state of a project between hosts, or answers such a request.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="Id">The task that provides the state, or the run that changed it.</param>
internal sealed record WorkspaceMessage(Guid ProjectId, Guid Id)
{
    /// <summary>Gets the commit that is the state of the project.</summary>
    public string Commit { get; init; } = string.Empty;

    /// <summary>Gets the commits a host already has.</summary>
    public string[] Known { get; init; } = [];

    /// <summary>Gets the hash of the file that contains the commit, or an empty string.</summary>
    public string File { get; init; } = string.Empty;

    /// <summary>Gets the address of the project on a server such as GitHub without an account, or an empty string. An agent in the cloud gets the project from there.</summary>
    public string Remote { get; init; } = string.Empty;

    /// <summary>Gets the repository on the same host that contains the commit, or an empty string.</summary>
    public string Folder { get; init; } = string.Empty;
}
