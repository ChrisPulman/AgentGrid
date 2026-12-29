// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Remembers how the grid uses a node. The agent's own settings on its host are never changed.</summary>
/// <param name="HostId">The host.</param>
/// <param name="InstallationId">The agent on the host.</param>
/// <param name="Model">The model, or an empty string for the agent's own choice.</param>
/// <param name="Effort">The effort, or an empty string for the agent's own choice.</param>
/// <param name="Permission">What the agent may do without asking.</param>
/// <param name="WorkingDirectory">The folder on the host, or an empty string for the host's own choice.</param>
/// <param name="Instructions">The standing instructions.</param>
/// <param name="IsWorker">Whether orchestrators may give it work.</param>
/// <param name="Rank">Its place among the orchestrators, starting at one, or zero when it never leads.</param>
internal sealed record NodeSetup(
    Guid HostId,
    string InstallationId,
    string Model,
    string Effort,
    PermissionLevel Permission,
    string WorkingDirectory,
    string Instructions,
    bool IsWorker,
    int Rank)
{
    /// <summary>Gets the user-selected lower-cost model, or empty when disabled.</summary>
    public string EconomyModel { get; init; } = string.Empty;

    /// <summary>Gets the optional weekly availability window.</summary>
    public NodeAvailability? Availability { get; init; }

    /// <summary>Gets a value indicating whether the agent plans and runs a whole workflow of agents for a big task.</summary>
    public bool IsUltracode { get; init; }

    /// <summary>Gets the expected Copilot cloud runner operating system, or empty for its default.</summary>
    public string CloudPlatform { get; init; } = string.Empty;
}
