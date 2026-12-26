// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Orchestration;

/// <summary>Is one answer to choose from as an orchestrator writes it.</summary>
/// <param name="Label">The answer.</param>
/// <param name="Description">What it means.</param>
/// <param name="Recommended">Whether the orchestrator recommends it.</param>
internal sealed record PlannedOption(string? Label, string? Description, bool Recommended);
