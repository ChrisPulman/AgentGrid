// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Drivers;

/// <summary>Knows how to get the programs of agents.</summary>
/// <param name="Install">Installs a missing agent.</param>
/// <param name="FindUpdate">Finds a newer version of an agent, or null to leave that out.</param>
internal sealed record AgentPackaging(
    Func<AgentPackage, CancellationToken, Task> Install,
    Func<AgentSpec, string, CancellationToken, Task<AgentUpdate>>? FindUpdate);
