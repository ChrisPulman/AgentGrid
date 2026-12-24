// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a run or task that a host remembers.</summary>
/// <param name="RunId">The run or task.</param>
/// <param name="IsTask">Whether an orchestrator leads it.</param>
/// <param name="Epoch">How often the task has changed hands. The highest number is in charge.</param>
/// <param name="Phase">The current phase.</param>
/// <param name="Prompt">What was asked.</param>
internal sealed record RunSummary(
    Guid RunId,
    bool IsTask,
    int Epoch,
    RunPhase Phase,
    string Prompt);
