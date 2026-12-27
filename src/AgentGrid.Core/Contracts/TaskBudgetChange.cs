// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Applies an explicitly reviewed budget to paused work and requests a resume.</summary>
/// <param name="TaskId">The paused task.</param>
/// <param name="Budget">The replacement policy, or null to explicitly remove limits.</param>
internal sealed record TaskBudgetChange(Guid TaskId, TaskBudget? Budget);
