// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>The account and project explicitly selected before previewing exported history.</summary>
/// <param name="Kind">The history format.</param>
/// <param name="HostId">Its original host.</param>
/// <param name="InstallationId">Its configured account.</param>
/// <param name="Account">Its display label.</param>
/// <param name="ProjectId">The selected project.</param>
internal sealed record SessionImportOrigin(AgentKind Kind, Guid HostId, string InstallationId, string Account, Guid ProjectId);
