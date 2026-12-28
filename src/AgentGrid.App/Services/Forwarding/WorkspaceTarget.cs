// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Forwarding;

/// <summary>Identifies an exact native workspace on a paired host.</summary>
/// <param name="HostId">The paired computer.</param>
/// <param name="HostName">Its display name.</param>
/// <param name="Folder">The native workspace path.</param>
internal sealed record WorkspaceTarget(Guid HostId, string HostName, string Folder)
{
    /// <summary>Gets the project lifetime even when another project uses the same folder.</summary>
    internal Guid ProjectId { get; init; }
}
