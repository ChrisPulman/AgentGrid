// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>Maps one installed agent to an explicitly shared account.</summary>
/// <param name="HostId">The host identity.</param>
/// <param name="InstallationId">The installed provider identity.</param>
/// <param name="PoolId">The shared pool identity.</param>
internal sealed record QuotaPoolOverride(Guid HostId, string InstallationId, string PoolId);
