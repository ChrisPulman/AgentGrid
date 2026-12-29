// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Keeps external launches within their fixed node policy.</summary>
internal sealed partial class OrchestratorService
{
    /// <summary>Starts or confirms one validated external task.</summary>
    /// <param name="request">Fixed-policy request.</param>
    /// <param name="master">Authenticated owner.</param>
    /// <exception cref="InvalidOperationException">A retained identifier belongs to different work.</exception>
    internal void StartExternal(TaskRequest request, string master)
    {
        lock (_gate)
        {
            if (_tasks.TryGetValue(request.TaskId, out var existing))
            {
                var known = existing.State.Request;
                if (!SameMaster(master, existing.State.MemoryMaster) || !SameExternalTask(known, request))
                {
                    throw new InvalidOperationException("The external task identifier is already in use.");
                }

                return;
            }

            StartCore(request, null, master);
        }
    }

    /// <summary>Checks the retained request when a client retries after a lost acknowledgement.</summary>
    /// <param name="known">Accepted task.</param>
    /// <param name="request">Retry proposal.</param>
    /// <returns>Whether the retry matches.</returns>
    private static bool SameExternalTask(TaskRequest known, TaskRequest request) =>
        known.ExternalClient == request.ExternalClient && known.Prompt == request.Prompt && known.Budget == request.Budget && known.Device == request.Device
        && known.Project?.Id == request.Project?.Id && known.Orchestrators is [var leader] && request.Orchestrators is [var retry] && leader == retry;

    /// <summary>Protects task persistence before admission.</summary>
    /// <param name="request">Proposed task.</param>
    /// <exception cref="InvalidOperationException">A likely credential was detected.</exception>
    private static void RequireSafeDraft(TaskRequest request)
    {
        if (DraftSecrets.Contains(request.Prompt))
        {
            throw new InvalidOperationException("Remove the suspected credential and request a project secret by name.");
        }
    }

    /// <summary>Rejects ordinary branches and queued turns originating in external work.</summary>
    /// <param name="request">Proposed task.</param>
    /// <exception cref="InvalidOperationException">The proposal inherits an external scope.</exception>
    private void RequireExternalContinuation(TaskRequest request)
    {
        if (IsExternal(request.PreviousId) || IsExternal(request.BranchSourceId))
        {
            throw new InvalidOperationException("External tasks cannot create branches or continuation tasks.");
        }
    }

    /// <summary>Checks the retained external marker.</summary>
    /// <param name="id">Task identity.</param>
    /// <returns>Whether the task is externally scoped.</returns>
    private bool IsExternal(Guid id) => Find(id)?.State.Request.ExternalClient is { } client && client != Guid.Empty;

    /// <summary>Starts a proposal after the entry point has checked its task policy.</summary>
    /// <param name="request">Validated task.</param>
    /// <param name="follower">Optional event subscriber.</param>
    /// <param name="master">Authenticated Master.</param>
    /// <exception cref="InvalidOperationException">The prompt contains a likely credential.</exception>
    private void StartCore(TaskRequest request, FrameSender? follower, string master)
    {
        RequireSafeDraft(request);
        RequireNormalContinuation(request);
        request = request with { MemoryBinding = default };
        var state = new TaskState { Request = request, Active = FindOwn(request), Session = request.SessionId, MemoryMaster = master };
        new ProjectPolicies(_store.Folder).RequireSupported(request.Project?.Id ?? Guid.Empty, request.Project?.FindFolder(_selfId) ?? string.Empty);
        ActiveTask task;
        lock (_gate)
        {
            if (_tasks.TryGetValue(request.TaskId, out var existing))
            {
                if (follower is not null && CanAttach(existing.State, master))
                {
                    existing.Log.Attach(follower, 0);
                }

                return;
            }

            ContinueMemory(state);
            task = Add(state);
            if (follower is not null)
            {
                task.Log.Attach(follower, 0);
            }
        }

        if (state.Active < 0)
        {
            state.IsFinished = true;
            state.End = new(RunPhase.Failed, RunFailure.Refused, "None of the orchestrators is on this host.");
            task.Work = Task.CompletedTask;
            task.Log.SetPhase(0, state.End);
        }
        else
        {
            Launch(task);
        }

        Announce();
    }
}
