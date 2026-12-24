// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes an open pull request.</summary>
/// <param name="Number">The number.</param>
/// <param name="Title">The title.</param>
/// <param name="Branch">The branch with the changes.</param>
/// <param name="Target">The branch it should be merged into.</param>
/// <param name="Url">The address of its page.</param>
/// <param name="Checks">The state of its checks.</param>
/// <param name="HasConflicts">Whether it conflicts with its target.</param>
/// <param name="IsDraft">Whether it is not ready for review.</param>
internal sealed record PullRequest(
    int Number,
    string Title,
    string Branch,
    string Target,
    string Url,
    CheckState Checks,
    bool HasConflicts,
    bool IsDraft);
