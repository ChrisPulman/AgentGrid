// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Teams;

namespace AgentGrid.TeamsRelay;

/// <summary>Delivers messages to a verified Teams service address.</summary>
internal interface ITeamsSender
{
    /// <summary>Sends one activity.</summary>
    /// <param name="address">Trusted destination.</param>
    /// <param name="reply">Master response.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>The completed delivery.</returns>
    Task SendAsync(TeamsAddress address, TeamsReply reply, CancellationToken token);
}
