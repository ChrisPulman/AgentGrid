// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Generation;

/// <summary>Identifies the editable text to draft.</summary>
internal enum GenerationPurpose
{
    /// <summary>A task title.</summary>
    Title = 0,
    /// <summary>A Git branch name.</summary>
    Branch = 1,
    /// <summary>A pull request title and body.</summary>
    PullRequest = 2,
    /// <summary>A cleaned transcript.</summary>
    Cleanup = 3,
}
