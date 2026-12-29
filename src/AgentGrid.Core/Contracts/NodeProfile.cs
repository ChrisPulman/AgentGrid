// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes how a master wants to use one node. The node's own setup stays as it is.</summary>
/// <param name="HostId">The host.</param>
/// <param name="InstallationId">The agent on that host.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Model">The model, or an empty string for the agent's default.</param>
/// <param name="Effort">The effort, or an empty string for the agent's default.</param>
/// <param name="Permission">What the agent may do without asking.</param>
/// <param name="WorkingDirectory">The folder to work in, or an empty string for the host's default.</param>
/// <param name="Instructions">Extra instructions.</param>
internal sealed record NodeProfile(
    Guid HostId,
    string InstallationId,
    string Name,
    string Model,
    string Effort,
    PermissionLevel Permission,
    string WorkingDirectory,
    string Instructions)
{
    /// <summary>Gets a value indicating whether the agent plans and runs a whole workflow of agents for a big task.</summary>
    public bool IsUltracode { get; init; }

    /// <summary>Gets the optional lower-cost model designated by the user for suitable delegated work.</summary>
    public string EconomyModel { get; init; } = string.Empty;

    /// <summary>Gets the expected Copilot cloud runner operating system, or empty for its default.</summary>
    public string CloudPlatform { get; init; } = string.Empty;

    /// <summary>Gets the weekly availability window, or null for unrestricted availability.</summary>
    public NodeAvailability? Availability { get; init; }

    /// <summary>Checks whether two profiles use the same node.</summary>
    /// <param name="other">The other profile.</param>
    /// <returns>Whether they do.</returns>
    internal bool IsSameNode(NodeProfile other) => HostId == other.HostId && InstallationId == other.InstallationId;
}
