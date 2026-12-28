// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>The selected forge account and repository.</summary>
/// <param name="GitLab">Whether the service is GitLab.</param>
/// <param name="Host">The validated service hostname.</param>
/// <param name="Repository">Owner and repository path.</param>
/// <param name="Account">Active login on this node.</param>
/// <param name="Url">The validated address.</param>
internal sealed record ForgeTarget(bool GitLab, string Host, string Repository, string Account, string Url);
