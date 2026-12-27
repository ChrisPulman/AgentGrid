// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.Updates;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Hosting;

/// <summary>Holds the parts of a host that its sessions share.</summary>
/// <param name="Settings">The owner's settings.</param>
/// <param name="Identity">The host's identity.</param>
/// <param name="Limits">The limits in force.</param>
/// <param name="Catalog">The agents.</param>
/// <param name="Scheduler">The runs.</param>
/// <param name="Grid">The other hosts.</param>
/// <param name="Orchestrator">The tasks.</param>
/// <param name="Schedule">The tasks that start at set times.</param>
/// <param name="Calls">The calls that have one answer.</param>
/// <param name="Updates">Updates this host.</param>
/// <param name="Addresses">The addresses at which other machines can reach the host now.</param>
internal sealed record NodeServices(
    OwnerSettings Settings,
    NodeIdentity Identity,
    NodeLimitsPolicy Limits,
    AgentCatalog Catalog,
    RunScheduler Scheduler,
    GridDirectory Grid,
    OrchestratorService Orchestrator,
    ScheduleService Schedule,
    CallService Calls,
    UpdateService Updates,
    StateSignal<string[]> Addresses)
{
    /// <summary>Fills in the values a request leaves to the host, and drops what the peer may not claim.</summary>
    /// <param name="access">Who hands the run in.</param>
    /// <param name="request">The request.</param>
    /// <returns>The complete request.</returns>
    internal RunRequest Complete(PeerAccess access, RunRequest request) => request with
    {
        WorkingDirectory = request.WorkingDirectory.Length > 0 || request.ProjectId != Guid.Empty ? request.WorkingDirectory : Settings.Current.DefaultFolder,
        MasterHostId = access.IsOwn && request.MasterHostId == Identity.Id ? Identity.Id : Guid.Empty,
        Instructions = HostRules.AddTo(request.Instructions),
    };

    /// <summary>Drops from a task what the peer may not claim. Only the user of this host can say that they sit at it.</summary>
    /// <param name="access">Who hands the task in.</param>
    /// <param name="request">The task.</param>
    /// <returns>The task as this host accepts it.</returns>
    internal TaskRequest Complete(PeerAccess access, TaskRequest request) =>
        access.IsOwn || request.MasterHostId != Identity.Id ? request : request with { MasterHostId = Guid.Empty };

    /// <summary>Drops from scheduled tasks what the peer may not claim.</summary>
    /// <param name="access">Who hands the tasks in.</param>
    /// <param name="agenda">The tasks.</param>
    /// <returns>The tasks as this host accepts them.</returns>
    internal Agenda Complete(PeerAccess access, Agenda agenda) =>
        access.IsOwn || agenda.MasterHostId != Identity.Id ? agenda : agenda with { MasterHostId = Guid.Empty };

    /// <summary>Lists the runs and tasks this host remembers.</summary>
    /// <returns>The runs and tasks.</returns>
    internal RunSummary[] ListRuns() => [.. Orchestrator.Snapshot(), .. Scheduler.Snapshot()];
}
