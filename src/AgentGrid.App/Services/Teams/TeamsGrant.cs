// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>A session permission for one user and one project.</summary>
/// <param name="User">Entra object identifier.</param>
/// <param name="Project">Project identifier.</param>
/// <param name="Start">Start tasks and follow-ups.</param>
/// <param name="Steer">Steer the orchestrator.</param>
/// <param name="Approve">Decide permission requests.</param>
/// <param name="Results">Share final results.</param>
/// <param name="Memory">Allow memory continuity.</param>
/// <param name="Channels">Allow public channel interaction.</param>
internal sealed record TeamsGrant(Guid User, Guid Project, bool Start, bool Steer, bool Approve, bool Results, bool Memory, bool Channels);
