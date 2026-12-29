// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Teams;

/// <summary>A verified Teams activity stripped of external delivery addresses.</summary>
/// <param name="Id">Teams activity identifier within its conversation.</param>
/// <param name="Tenant">Entra tenant.</param>
/// <param name="User">Entra object identifier.</param>
/// <param name="Conversation">Conversation scope.</param>
/// <param name="Thread">Root activity for a channel thread.</param>
/// <param name="Channel">Whether other members can see replies.</param>
/// <param name="Text">User command.</param>
internal sealed record TeamsInbound(string Id, Guid Tenant, Guid User, string Conversation, string Thread, bool Channel, string Text);
