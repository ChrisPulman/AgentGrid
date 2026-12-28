// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>A pending approval summary without a response capability.</summary>
/// <param name="ApprovalId">The host identifier.</param>
/// <param name="Lane">The agent lane.</param>
/// <param name="Title">The bounded public title.</param>
/// <param name="Detail">The bounded public detail.</param>
internal sealed record TaskThreadPending(int ApprovalId, int Lane, string Title, string Detail);
