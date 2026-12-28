// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Retains a bot and its private owner authority.</summary>
/// <param name="Owner">Authenticated owner's credential hash.</param>
/// <param name="Definition">Approved bot settings.</param>
/// <param name="Revoked">Whether future calls are prohibited.</param>
/// <param name="Runs">Retained execution history.</param>
internal sealed record BotRegistryEntry(string Owner, BotDefinition Definition, bool Revoked, BotRun[] Runs);
