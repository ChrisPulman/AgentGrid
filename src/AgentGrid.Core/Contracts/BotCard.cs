// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A scoped view of one identity.</summary>
/// <param name="Id">Bot identity.</param>
/// <param name="Name">Display name.</param>
/// <param name="Revoked">Whether the owner has disabled this bot.</param>
/// <param name="Definition">Settings visible only to the owner.</param>
/// <param name="Runs">Owner-visible history.</param>
internal sealed record BotCard(Guid Id, string Name, bool Revoked, BotDefinition? Definition, BotRun[] Runs);
