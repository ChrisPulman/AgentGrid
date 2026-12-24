// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Hosting;

/// <summary>Holds the parts of a host that its sessions share.</summary>
/// <param name="Settings">The owner's settings.</param>
/// <param name="Identity">The host's identity.</param>
/// <param name="Limits">The limits in force.</param>
/// <param name="Catalog">The agents.</param>
/// <param name="Scheduler">The runs.</param>
/// <param name="Grid">The other hosts.</param>
/// <param name="Orchestrator">The tasks.</param>
/// <param name="Calls">The calls that have one answer.</param>
internal sealed record NodeServices(
    OwnerSettings Settings,
    NodeIdentity Identity,
    NodeLimitsPolicy Limits,
    AgentCatalog Catalog,
    RunScheduler Scheduler,
    GridDirectory Grid,
    OrchestratorService Orchestrator,
    CallService Calls)
{
    /// <summary>Fills in the values a request leaves to the host.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The complete request.</returns>
    internal RunRequest Complete(RunRequest request) =>
        request.WorkingDirectory.Length > 0 || request.ProjectId != Guid.Empty ? request : request with { WorkingDirectory = Settings.Current.DefaultFolder };

    /// <summary>Lists the runs and tasks this host remembers.</summary>
    /// <returns>The runs and tasks.</returns>
    internal RunSummary[] ListRuns() => [.. Orchestrator.Snapshot(), .. Scheduler.Snapshot()];
}
