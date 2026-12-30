// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Owner-confirmed activation on the current task leader.</summary>
internal sealed partial class OrchestratorService
{
    /// <summary>Requires explicit confirmation even for in-process calls.</summary>
    /// <param name="operation">The requested scope.</param>
    /// <param name="confirmation">The owner's confirmation.</param>
    /// <exception cref="IOException">Confirmation is missing.</exception>
    private static void RequireConsent(string operation, string confirmation)
    {
        if (confirmation != operation)
        {
            throw new IOException("Confirm memory activation for this task.");
        }
    }

    /// <summary>Checks the local owner before disclosing any consent state.</summary>
    /// <param name="master">Authenticated Master identity.</param>
    /// <param name="taskId">Requested task.</param>
    /// <returns>The current local task.</returns>
    /// <exception cref="IOException">The caller cannot manage this task here.</exception>
    private ActiveTask RequireMemoryOwner(string master, Guid taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task) || task.State.Active < 0 || task.State.Leader.HostId != _selfId
            || task.End == TaskEnd.TakenOver || !SameMaster(master, task.State.MemoryMaster))
        {
            throw new IOException(HostCalls.MemoryUnavailable);
        }

        return task;
    }

    /// <summary>Checks project policy, then revalidates ownership after the asynchronous check.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="taskId">Selected task.</param>
    /// <param name="operation">The requested scope.</param>
    /// <param name="confirmation">Explicit consent.</param>
    /// <param name="token">Host lifetime.</param>
    /// <returns>Completion of durable activation.</returns>
    /// <exception cref="IOException">Ownership or policy prevents activation.</exception>
    private async Task EnableMemoryAsync(string master, Guid taskId, string operation, string confirmation, CancellationToken token)
    {
        RequireConsent(operation, confirmation);
        var cloud = operation == HostCalls.EnableCloudMemory;
        ActiveTask task;
        lock (_gate)
        {
            task = RequireMemoryOwner(master, taskId);
            var request = task.State.Request;
            if (request.BotId != Guid.Empty || request.ExternalClient != Guid.Empty || (cloud && !request.SharedMemory))
            {
                throw new IOException(HostCalls.MemoryUnavailable);
            }
        }

        var state = task.State;
        await CheckMemoryPolicyAsync(state, cloud, token).ConfigureAwait(false);

        lock (_gate)
        {
            using (state.EnterMemoryScope())
            {
                if (RequireMemoryOwner(master, taskId) != task)
                {
                    throw new IOException(HostCalls.MemoryUnavailable);
                }

                if (cloud ? state.Request.AllowCloudMemory : state.Request.SharedMemory)
                {
                    return;
                }

                ActivateMemory(task, cloud);
            }
        }

        SendSaved(task);
    }

    /// <summary>Checks managed settings before changing local or hosted access.</summary>
    /// <param name="state">The selected task.</param>
    /// <param name="cloud">Whether cloud export was requested.</param>
    /// <param name="token">The host lifetime.</param>
    /// <returns>The policy check.</returns>
    /// <exception cref="IOException">Policy blocks memory or export.</exception>
    private async Task CheckMemoryPolicyAsync(TaskState state, bool cloud, CancellationToken token)
    {
        var policies = new ProjectPolicies(_store.Folder);
        var report = await policies.Management.InspectAsync(state.Request.Project?.Id ?? Guid.Empty, state.ProjectFolder, token).ConfigureAwait(false);
        if (!report.Success || Array.Exists(report.Settings, static item => item.Name == Managed.ManagedRules.Memory && item.Value == bool.FalseString)
            || (cloud && Array.Exists(report.Settings, static item => item.Name == Managed.ManagedRules.Export && item.Value == bool.FalseString)))
        {
            throw new IOException("Project policy does not allow shared task memory.");
        }
    }

    /// <summary>Publishes a fresh local binding only after persisting it in a consistent checkpoint.</summary>
    /// <param name="task">The authenticated task under both locks.</param>
    /// <param name="cloud">Whether the owner approved hosted recall.</param>
    /// <exception cref="IOException">The leader has changed.</exception>
    private void ActivateMemory(ActiveTask task, bool cloud)
    {
        var state = task.State;
        var saved = _store.ReadCheckpoint(state.Request.TaskId);
        if (saved.Request.TaskId != state.Request.TaskId || saved.Epoch != state.Epoch || saved.Active != state.Active || saved.Request.SharedMemory != cloud)
        {
            throw new IOException(HostCalls.MemoryUnavailable);
        }

        if (!cloud)
        {
            saved.MemoryId = Guid.NewGuid();
            saved.MemoryGeneration = 0;
        }

        saved.Request = saved.Request with { SharedMemory = true, AllowCloudMemory = cloud };
        saved.Request = saved.Request with { MemoryBinding = saved.Binding };
        _store.SaveTask(saved.Request.TaskId, JsonSerializer.SerializeToUtf8Bytes(saved, EngineJsonContext.Default.TaskState));
        saved.Result = string.Empty;
        task.Keep(JsonSerializer.SerializeToUtf8Bytes(saved, EngineJsonContext.Default.TaskState));
        if (!cloud)
        {
            BindMemory(saved);
            state.MemoryId = saved.MemoryId;
            state.MemoryGeneration = saved.MemoryGeneration;
            state.Memory = saved.Memory;
        }

        state.Request = state.Request with { SharedMemory = true, AllowCloudMemory = cloud, MemoryBinding = saved.Binding };
    }
}
