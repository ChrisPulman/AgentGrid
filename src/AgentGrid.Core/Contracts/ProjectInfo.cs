// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a project the user works on.</summary>
/// <param name="Id">The identity of the project, which is the same on all hosts.</param>
/// <param name="Name">The name.</param>
/// <param name="Remote">The address to clone from, or an empty string.</param>
/// <param name="Folders">Where the project is on each host.</param>
internal sealed record ProjectInfo(Guid Id, string Name, string Remote, ProjectFolder[] Folders)
{
    /// <summary>Finds the project on a host.</summary>
    /// <param name="hostId">The host.</param>
    /// <returns>The folder, or an empty string when the host does not have the project.</returns>
    internal string FindFolder(Guid hostId) => Array.Find(Folders, folder => folder.HostId == hostId)?.Path ?? string.Empty;

    /// <summary>Sets where the project is on a host.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="path">The folder.</param>
    /// <returns>The changed project.</returns>
    internal ProjectInfo WithFolder(Guid hostId, string path) =>
        this with { Folders = [.. Array.FindAll(Folders, folder => folder.HostId != hostId), new(hostId, path)] };
}
