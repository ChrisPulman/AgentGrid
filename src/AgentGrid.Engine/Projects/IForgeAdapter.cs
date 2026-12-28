// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Implements the forge-specific review and publication operations.</summary>
internal interface IForgeAdapter
{
    /// <summary>Lists open changes.</summary>
    /// <param name="target">Validated destination.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>Open changes.</returns>
    Task<ForgeChange[]> ListAsync(ForgeTarget target, CancellationToken token);

    /// <summary>Inspects the reviewed branch tips and gates.</summary>
    /// <param name="target">Validated destination.</param>
    /// <param name="number">Change number.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>Current evidence.</returns>
    Task<ForgeReview> ReadAsync(ForgeTarget target, int number, CancellationToken token);

    /// <summary>Opens a change against an already published branch.</summary>
    /// <param name="target">Validated destination.</param>
    /// <param name="branch">Source branch.</param>
    /// <param name="head">Source commit.</param>
    /// <param name="basis">Destination branch.</param>
    /// <param name="title">Reviewed title.</param>
    /// <param name="body">Reviewed details.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>Published URL.</returns>
    Task<string> PublishAsync(ForgeTarget target, string branch, string head, string basis, string title, string body, CancellationToken token);

    /// <summary>Merges the inspected change with a server-side head check.</summary>
    /// <param name="target">Validated destination.</param>
    /// <param name="review">Fresh inspection.</param>
    /// <param name="method">Selected strategy.</param>
    /// <param name="token">Stops the request.</param>
    /// <returns>The merge operation.</returns>
    Task MergeAsync(ForgeTarget target, ForgeReview review, string method, CancellationToken token);
}
