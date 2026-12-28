// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Workflows;

/// <summary>One durable transition on the timeline.</summary>
/// <param name="At">Transition time.</param>
/// <param name="Index">Step position.</param>
/// <param name="Phase">Transition name.</param>
/// <param name="ChildId">Associated task.</param>
/// <param name="Detail">Output or reason.</param>
internal sealed record WorkflowEvent(
    DateTimeOffset At,
    int Index,
    string Phase,
    Guid ChildId,
    string Detail);
