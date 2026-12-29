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
    internal RunRequest Complete(PeerAccess access, RunRequest request)
    {
        var folder = request.WorkingDirectory.Length > 0 || request.ProjectId != Guid.Empty ? request.WorkingDirectory : Settings.Current.DefaultFolder;
        RequirePath(access, folder, request.TaskId);
        return request with
        {
            WorkingDirectory = folder,
            MasterHostId = access.IsOwn && request.MasterHostId == Identity.Id ? Identity.Id : Guid.Empty,
            Instructions = HostRules.AddTo(request.Instructions),
        };
    }

    /// <summary>Drops from a task what the peer may not claim. Only the user of this host can say that they sit at it.</summary>
    /// <param name="access">Who hands the task in.</param>
    /// <param name="request">The task.</param>
    /// <returns>The task as this host accepts it.</returns>
    /// <exception cref="InvalidOperationException">Bot execution must be authorized by its policy.</exception>
    internal TaskRequest Complete(PeerAccess access, TaskRequest request)
    {
        if (request.BotId != Guid.Empty && access.Role == PeerRole.Master)
        {
            throw new InvalidOperationException("Start bot runs through their approved bot policy.");
        }

        RequireTaskPaths(access, request);
        return access.IsOwn || request.MasterHostId != Identity.Id ? request : request with { MasterHostId = Guid.Empty };
    }

    /// <summary>Drops from scheduled tasks what the peer may not claim.</summary>
    /// <param name="access">Who hands the tasks in.</param>
    /// <param name="agenda">The tasks.</param>
    /// <returns>The tasks as this host accepts them.</returns>
    internal Agenda Complete(PeerAccess access, Agenda agenda)
    {
        foreach (var project in agenda.Projects)
        {
            RequirePath(access, project.FindFolder(Identity.Id));
        }

        RequireProfiles(access, agenda.Orchestrators);
        RequireProfiles(access, agenda.Workers);
        return access.IsOwn || agenda.MasterHostId != Identity.Id ? agenda : agenda with { MasterHostId = Guid.Empty };
    }

    /// <summary>Checks all local locations before a task or queue can use them.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <param name="request">Requested task.</param>
    internal void RequireTaskPaths(PeerAccess access, TaskRequest request)
    {
        RequirePath(access, request.Project?.FindFolder(Identity.Id) ?? string.Empty);
        RequireProfiles(access, request.Orchestrators);
        RequireProfiles(access, request.Workers);
    }

    /// <summary>Maps an authenticated provider connection to the pairing that owns device approval.</summary>
    /// <param name="access">Authenticated sender, never a field supplied in a run request.</param>
    /// <param name="task">Parent task.</param>
    /// <returns>The local pairing hash, or null for unknown or ambiguous owners.</returns>
    internal string? DeviceOwner(PeerAccess access, Guid task)
    {
        if (access.IsProviderLink)
        {
            return Orchestrator.DeviceOwner(task);
        }

        var owner = access.Role == PeerRole.Master ? access.Hash : Grid.FindMemoryPeer(access.Hash).Master;
        return string.IsNullOrEmpty(owner) ? null : owner;
    }

    /// <summary>Lists the runs and tasks this host remembers.</summary>
    /// <returns>The runs and tasks.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal RunSummary[] ListRuns() => ListRuns(default);

    /// <summary>Lists only bot work owned by the authenticated Master.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <returns>Visible task and provider summaries.</returns>
    internal RunSummary[] ListRuns(PeerAccess access)
    {
        var master = access.Role == PeerRole.Master ? access.Hash : string.Empty;
        List<RunSummary> result = [.. Orchestrator.Snapshot(master)];
        foreach (var run in Scheduler.Snapshot())
        {
            if (AllowsRun(access, run.RunId))
            {
                result.Add(run);
            }
        }

        return [.. result];
    }

    /// <summary>Checks the parent task before exposing or controlling a provider run.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <param name="id">Task or provider run.</param>
    /// <returns>Whether this peer may operate on it.</returns>
    internal bool AllowsRun(PeerAccess access, Guid id)
    {
        var taskId = Scheduler.Find(id)?.Request.TaskId ?? id;
        var master = CallerMaster(access, taskId);
        return Orchestrator.AllowsTask(id, master) && Orchestrator.AllowsTask(taskId, master);
    }

    /// <summary>Checks local provider defaults while leaving remote host paths to their own policy.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <param name="profiles">Selected agents.</param>
    private void RequireProfiles(PeerAccess access, NodeProfile[] profiles)
    {
        foreach (var profile in profiles)
        {
            if (profile.HostId == Identity.Id)
            {
                RequirePath(access, profile.WorkingDirectory.Length == 0 ? Settings.Current.DefaultFolder : profile.WorkingDirectory);
            }
        }
    }

    /// <summary>Applies the persistent bot workspace restriction to ordinary Master requests.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <param name="path">Requested local location.</param>
    /// <param name="parent">Known bot parent for an internal provider attempt.</param>
    private void RequirePath(PeerAccess access, string path, Guid parent = default)
    {
        if (Calls.Bots is { } bots)
        {
            BotPaths.Require(bots.Registry, CallerMaster(access, parent), path);
        }
    }

    /// <summary>Uses the retained owner for a local internal run only when its parent is already known.</summary>
    /// <param name="access">Authenticated peer.</param>
    /// <param name="parent">Known parent task.</param>
    /// <returns>The local owner or the peer's mapped pairing.</returns>
    private string CallerMaster(PeerAccess access, Guid parent)
    {
        if (access.IsProviderLink && Orchestrator.IsBotTask(parent))
        {
            return Orchestrator.BotMaster(parent);
        }

        return access.Role == PeerRole.Master ? access.Hash : Grid.FindMemoryPeer(access.Hash ?? string.Empty).Master;
    }
}
