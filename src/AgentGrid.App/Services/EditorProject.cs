// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>An editor-visible project mapping.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="HostId">Its local host.</param>
/// <param name="Name">The displayed project name.</param>
/// <param name="Root">The local folder.</param>
internal sealed record EditorProject(Guid ProjectId, Guid HostId, string Name, string Root);
