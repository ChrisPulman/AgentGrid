// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Constructs the bounded task policy accepted from an external client.</summary>
internal static class ExternalTaskPolicy
{
    /// <summary>Checks the proposal and copies only its explicitly allowed fields.</summary>
    /// <param name="request">Proposal submitted by the Master.</param>
    /// <param name="host">This node.</param>
    /// <param name="ready">Whether the installation is a ready local provider.</param>
    /// <returns>The fixed-policy task.</returns>
    /// <exception cref="InvalidOperationException">The proposal exceeds the policy.</exception>
    internal static TaskRequest Require(TaskRequest request, Guid host, Func<string, bool> ready)
    {
        if (!Basic(request) || !EmptyCapabilities(request) || request.Orchestrators is not [var leader]
            || !LocalLeader(leader, host) || !ready(leader.InstallationId))
        {
            throw new InvalidOperationException("External tasks require a ready local read-only agent and an explicit project.");
        }

        var project = request.Project!;
        var folder = RequireFolder(request, host, leader);
        var agent = new NodeProfile(host, leader.InstallationId, leader.Name, leader.Model, leader.Effort, PermissionLevel.ReadOnly, folder, string.Empty);
        var scope = new ProjectInfo(project.Id, project.Name, string.Empty, [new(host, folder)]);
        return new(request.TaskId, request.Prompt, [agent], [], string.Empty, string.Empty) { ExternalClient = request.ExternalClient, Project = scope, Budget = request.Budget };
    }

    /// <summary>Seals interrupted work when its session grant can no longer be checked.</summary>
    /// <param name="state">Saved task.</param>
    /// <returns>Whether the task belonged to an external client.</returns>
    internal static bool Recover(TaskState state)
    {
        if (state.Request.ExternalClient == Guid.Empty)
        {
            return false;
        }

        state.SetQueue([]);
        if (!state.IsFinished)
        {
            state.IsFinished = true;
            state.End = new(RunPhase.Cancelled, RunFailure.None, "External task interrupted by node restart. Grant access again before starting new work.");
        }

        return true;
    }

    /// <summary>Checks identifiers, prompt and a finite local scope.</summary>
    /// <param name="request">Proposed task.</param>
    /// <returns>Whether the required public fields are valid.</returns>
    private static bool Basic(TaskRequest request)
    {
        const int maximumPrompt = 32_768;
        return request.TaskId != Guid.Empty && request.ExternalClient != Guid.Empty
            && request.Project is { Id: var id } && id != Guid.Empty
            && !string.IsNullOrWhiteSpace(request.Prompt) && request.Prompt.Length <= maximumPrompt;
    }

    /// <summary>Checks the one host folder and optional budget.</summary>
    /// <param name="request">Proposed task.</param>
    /// <param name="host">This node.</param>
    /// <param name="leader">Selected provider.</param>
    /// <returns>The local project folder.</returns>
    /// <exception cref="InvalidOperationException">The folder or budget is unavailable.</exception>
    private static string RequireFolder(TaskRequest request, Guid host, NodeProfile leader)
    {
        var project = request.Project!;
        var folder = project.FindFolder(host);
        if (project.Folders.Length != 1 || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)
            || leader.WorkingDirectory != folder || request.Budget is { IsValid: false })
        {
            throw new InvalidOperationException("The external project folder is unavailable.");
        }

        return folder;
    }

    /// <summary>Checks that authority cannot be carried in optional task fields.</summary>
    /// <param name="request">Proposed task.</param>
    /// <returns>Whether the proposal requests only the supported capability.</returns>
    private static bool EmptyCapabilities(TaskRequest request) =>
        EmptyContinuation(request) && request.Workers.Length == 0 && request.Tools.Length == 0
        && request.Attachments.Length == 0 && !request.SharedMemory && !request.AllowCloudMemory
        && !request.IsGoal && request.MemoryBinding == default && request.BotId == Guid.Empty;

    /// <summary>Checks that the task starts a new conversation.</summary>
    /// <param name="request">Proposed task.</param>
    /// <returns>Whether continuation and command fields are empty.</returns>
    private static bool EmptyContinuation(TaskRequest request) =>
        request.SessionId.Length == 0 && request.History.Length == 0 && request.ProviderCommand.Length == 0
        && request.PreviousId == Guid.Empty && request.BranchSourceId == Guid.Empty && request.OrderId == Guid.Empty;

    /// <summary>Checks the one provider profile.</summary>
    /// <param name="leader">Provider settings.</param>
    /// <param name="host">This node.</param>
    /// <returns>Whether the profile has the fixed permissions.</returns>
    private static bool LocalLeader(NodeProfile leader, Guid host) =>
        leader.HostId == host && leader.Permission == PermissionLevel.ReadOnly
        && leader.Instructions.Length == 0 && !leader.IsUltracode;
}
