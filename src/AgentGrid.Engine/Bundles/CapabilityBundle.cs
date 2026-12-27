// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Bundles;

/// <summary>A portable, owner-reviewed Claude Code local plugin.</summary>
internal sealed record CapabilityBundle
{
    /// <summary>Gets the stable bundle name.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the source the owner must verify.</summary>
    public required string Origin { get; init; }

    /// <summary>Gets the release identifier.</summary>
    public required string Version { get; init; }

    /// <summary>Gets the minimum run permission requested by its author.</summary>
    public required PermissionLevel Permission { get; init; }

    /// <summary>Gets plugin files with portable relative names.</summary>
    public required Dictionary<string, string> Files { get; init; }
}
