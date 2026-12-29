// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Teams;

/// <summary>A reply can only target a route received from this relay.</summary>
/// <param name="Route">Issued route.</param>
/// <param name="Reply">Outbound message.</param>
internal sealed record TeamsOutbound(Guid Route, TeamsReply Reply);
