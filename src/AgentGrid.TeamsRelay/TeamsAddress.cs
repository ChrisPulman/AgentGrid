// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.TeamsRelay;

/// <summary>A reply route accepted only from a verified Connector activity.</summary>
/// <param name="ServiceUrl">The signed and allowlisted Connector URL.</param>
/// <param name="Conversation">The Teams conversation identifier.</param>
/// <param name="Activity">The personal message or channel root identifier.</param>
/// <param name="BotId">The bot recipient identifier.</param>
internal sealed record TeamsAddress(string ServiceUrl, string Conversation, string Activity, string BotId);
