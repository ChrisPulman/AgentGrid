// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is the work an orchestrator hands out.</summary>
/// <param name="Tasks">The sub-tasks.</param>
/// <param name="Questions">What only the user can decide.</param>
/// <param name="Stop">The sub-tasks that are not needed any more.</param>
internal sealed record TaskPlan(PlannedTask[]? Tasks, PlannedQuestion[]? Questions = null, string[]? Stop = null);
