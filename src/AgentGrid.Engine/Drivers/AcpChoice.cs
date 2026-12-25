// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes one value of an agent's option.</summary>
/// <param name="Value">The value.</param>
/// <param name="Name">The name for people.</param>
/// <param name="Description">What it means.</param>
/// <param name="Efforts">The efforts of a model, or null when it does not name them.</param>
internal sealed record AcpChoice(string Value, string Name, string Description, string[]? Efforts = null);
