// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>A pending question that requires a human response through a trusted master.</summary>
/// <param name="ApprovalId">The pending approval.</param>
/// <param name="Lane">The event lane.</param>
/// <param name="Question">The human question.</param>
internal sealed record TaskQuestion(int ApprovalId, int Lane, RunQuestion Question);
