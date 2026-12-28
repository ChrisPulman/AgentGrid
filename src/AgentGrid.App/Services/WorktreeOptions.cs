// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Stores explicitly selected worktree preparation and cleanup settings without executing them.</summary>
internal sealed record WorktreeOptions
{
    /// <summary>Gets the starting Git reference.</summary>
    public string BaseRef { get; init; } = "HEAD";

    /// <summary>Gets whether the selected base should be refreshed before creation.</summary>
    public bool RefreshBase { get; init; }

    /// <summary>Gets the owner-reviewed setup command or commands.</summary>
    public string Setup { get; init; } = string.Empty;

    /// <summary>Gets the owner-reviewed teardown command or commands.</summary>
    public string Teardown { get; init; } = string.Empty;

    /// <summary>Gets the explicit script configuration.</summary>
    public string Scripts { get; init; } = string.Empty;

    /// <summary>Gets the explicit project-relative copy configuration.</summary>
    public string Copies { get; init; } = string.Empty;

    /// <summary>Gets the explicit project-relative sharing configuration.</summary>
    public string Shares { get; init; } = string.Empty;
}
