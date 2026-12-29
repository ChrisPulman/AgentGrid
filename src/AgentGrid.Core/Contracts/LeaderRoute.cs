// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Identifies a task leader without exposing instructions, working folders or access grants.</summary>
/// <param name="HostId">The computer running the leader.</param>
/// <param name="InstallationId">The installation on that computer.</param>
/// <param name="Model">The requested model.</param>
/// <param name="Effort">The requested effort.</param>
internal sealed record LeaderRoute(Guid HostId, string InstallationId, string Model, string Effort)
{
    /// <summary>Extracts the routing fields without retaining session or permission information.</summary>
    /// <param name="profile">The effective orchestrator.</param>
    /// <returns>Routing information for an independent request.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static LeaderRoute From(NodeProfile profile) => new(profile.HostId, profile.InstallationId, profile.Model, profile.Effort);
}
