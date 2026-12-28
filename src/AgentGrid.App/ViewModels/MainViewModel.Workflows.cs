// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Workflows;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Runs journaled workflow children through the existing authenticated task connections.</summary>
internal sealed partial class MainViewModel : IWorkflowHost
{
    /// <summary>Checks that each attempt is a new, isolated task.</summary>
    /// <param name="request">Submitted scope.</param>
    /// <returns>Whether the scope is supported.</returns>
    private static bool IsWorkflowTask(TaskRequest request) =>
        request.TaskId != Guid.Empty && !string.IsNullOrWhiteSpace(request.Prompt) && request.Orchestrators.Length == 1
        && request.SessionId.Length == 0 && request.PreviousId == Guid.Empty && request.ProviderCommand.Length == 0;

    /// <inheritdoc/>
    TaskRequest IWorkflowHost.Capture(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new InvalidOperationException("Write a workflow task first.");
        }

        if (Composer.HasAttachments || Composer.References.Count > 0)
        {
            throw new InvalidOperationException("Workflow tasks require a text prompt. Remove draft attachments and references before starting.");
        }

        var place = Projects.Selected;
        var line = _line.List(place);
        if (line.Length == 0)
        {
            throw new InvalidOperationException(_line.DescribeAbsence(place));
        }

        var request = CreateRequest(prompt, [line[0]], null, place, out _) with
        {
            IsGoal = Composer.IsGoal,
            Tools = Composer.ListPicked(),
            Budget = Composer.Budget.Read(),
            SharedMemory = Composer.SharedMemory,
            AllowCloudMemory = Composer.SharedMemory && Composer.AllowCloudMemory,
        };
        var problem = ValidateWorkflow(request);
        return problem.Length == 0 ? request : throw new InvalidOperationException(problem);
    }

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    string IWorkflowHost.Validate(TaskRequest template) => ValidateWorkflow(template);

    /// <inheritdoc/>
    bool IWorkflowHost.StartChild(TaskRequest request)
    {
        // A journaled identifier is never submitted again, including after reconnect or restoration.
        if (_threads.ContainsKey(request.TaskId) || ValidateWorkflow(request).Length > 0)
        {
            return false;
        }

        var leader = request.Orchestrators[0];
        var host = FindHost(leader.HostId)!;
        if (!host.Link.StartTask(request))
        {
            return false;
        }

        var summary = new RunSummary(request.TaskId, true, Guid.Empty, 0, RunPhase.Queued, request.Prompt) { Project = request.Project, Leader = $"{leader.Name} on {host.Name}" };
        var thread = Follow(summary, host.Saved.Id, null);
        thread.Leader = leader;
        thread.SharedMemory = request.SharedMemory;
        thread.AllowCloudMemory = request.AllowCloudMemory;
        SaveConversations();
        return true;
    }

    /// <inheritdoc/>
    WorkflowObservation IWorkflowHost.Observe(TaskRequest request)
    {
        if (request.Orchestrators.Length != 1 || !_threads.TryGetValue(request.TaskId, out var thread)
            || thread.TaskId != request.TaskId || thread.HostId != request.Orchestrators[0].HostId)
        {
            return new(null, string.Empty);
        }

        // Restored terminal transcripts remain useful while their host is offline. Active work must
        // be confirmed by the pinned host; an unconfirmed submission must never be retried here.
        if (!thread.Main.Phase.IsFinished && (!thread.IsConfirmed || FindHost(thread.HostId) is not { IsOnline: true }))
        {
            return new(null, string.Empty);
        }

        return new(thread.Main.Phase, thread.Main.Phase.IsFinished ? thread.Main.GetAnswer() : string.Empty);
    }

    /// <inheritdoc/>
    void IWorkflowHost.CancelChild(TaskRequest request)
    {
        if (request.Orchestrators.Length == 1)
        {
            // CancelRun queues the stop across a disconnect without sending a new task.
            FindHost(request.Orchestrators[0].HostId)?.Link.CancelRun(request.TaskId);
        }
    }

    /// <inheritdoc/>
    void IWorkflowHost.OpenChild(Guid taskId)
    {
        if (_threads.TryGetValue(taskId, out var thread))
        {
            Open(thread);
        }
    }

    /// <summary>Checks the pinned scope again immediately before a child can be submitted.</summary>
    /// <param name="request">The immutable settings captured for the workflow.</param>
    /// <returns>The reason to stop, or an empty string.</returns>
    private string ValidateWorkflow(TaskRequest request)
    {
        if (!IsWorkflowTask(request))
        {
            return "The workflow requires a new task pinned to one orchestrator.";
        }

        var leader = request.Orchestrators[0];
        if (FindHost(leader.HostId) is not { IsOnline: true } || _line.FindNode(leader) is not { IsReady: true } node)
        {
            return "The workflow's original orchestrator is unavailable. Reconnect it before continuing.";
        }

        if (request.Project is { } project && !MatchesWorkflowProject(project, leader.HostId))
        {
            return "The workflow project or its original host folder changed. Review the workflow before continuing.";
        }

        return node.ToProfile() != leader || leader.Permission > node.MaxPermission || (leader.IsUltracode && !node.HasUltracode)
            ? "The orchestrator's model, instructions, access, or capabilities changed. Review the workflow before continuing."
            : CheckWorkflowWorkers(request);
    }

    /// <summary>Checks the selected project folder.</summary>
    /// <param name="project">Pinned project.</param>
    /// <param name="host">Leader host.</param>
    /// <returns>Whether the mapping is unchanged.</returns>
    private bool MatchesWorkflowProject(ProjectInfo project, Guid host) =>
        Projects.Find(project.Id) is { IsNone: false } current && current.Info.Remote == project.Remote
        && current.Info.FindFolder(host) == project.FindFolder(host) && project.FindFolder(host).Length > 0;

    /// <summary>Checks the pinned worker profiles.</summary>
    /// <param name="request">Workflow task.</param>
    /// <returns>Any policy mismatch.</returns>
    private string CheckWorkflowWorkers(TaskRequest request)
    {
        var workers = ListNodes();
        foreach (var worker in request.Workers)
        {
            var current = workers.Find(candidate => candidate.HostId == worker.HostId && candidate.InstallationId == worker.InstallationId);
            if (current is null || !current.IsWorker || current.ToProfile() != worker || worker.Permission > current.MaxPermission
                || (worker.IsUltracode && !current.HasUltracode))
            {
                return "An allowed worker's access, model, instructions, or capabilities changed. Review the workflow before continuing.";
            }

            if (request.Project is { } scope && Projects.Find(scope.Id).Info.FindFolder(worker.HostId) != scope.FindFolder(worker.HostId))
            {
                return "An allowed worker's project folder changed. Review the workflow before continuing.";
            }
        }

        return string.Empty;
    }
}
