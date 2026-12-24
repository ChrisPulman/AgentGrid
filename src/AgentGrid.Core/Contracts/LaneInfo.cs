// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a sub-task and the node that works on it.</summary>
/// <param name="Title">What the sub-task is about.</param>
/// <param name="Node">The node.</param>
/// <param name="Host">The host of the node.</param>
/// <param name="Model">The model, or an empty string for the agent's default.</param>
/// <param name="Prompt">The full instructions.</param>
internal sealed record LaneInfo(
    string Title,
    string Node,
    string Host,
    string Model,
    string Prompt);
