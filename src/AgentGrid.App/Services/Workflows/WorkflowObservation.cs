// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Last observed child state.</summary>
/// <param name="Phase">Null until the task is known.</param>
/// <param name="Output">Result or diagnostic.</param>
internal sealed record WorkflowObservation(
    RunPhase? Phase,
    string Output);
