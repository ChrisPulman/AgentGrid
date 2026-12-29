// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>A project the operator can grant.</summary>
/// <param name="Id">Stable project identifier.</param>
/// <param name="Name">Display name.</param>
internal sealed record TeamsProject(Guid Id, string Name);
