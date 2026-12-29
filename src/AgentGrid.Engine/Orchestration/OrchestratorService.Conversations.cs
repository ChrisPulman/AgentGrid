// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Appends turns without replacing entries already accepted by the Master.</summary>
internal sealed partial class OrchestratorService
{
    /// <summary>Accepts one order once, including across lost acknowledgements.</summary>
    /// <param name="master">Authenticated Master.</param>
    /// <param name="order">Parent, prompt and stable order identifier.</param>
    /// <param name="queue">Whether the current turn may still be running.</param>
    /// <param name="requireWorkspace">Current host authorization check.</param>
    /// <returns>The launched child or an empty identifier for queued work.</returns>
    /// <exception cref="InvalidOperationException">The parent or order cannot be used.</exception>
    internal Guid ContinueThread(string master, QueuedTask order, bool queue, Action<string, string> requireWorkspace)
    {
        var parent = Find(order.TaskId);
        if (parent is null || !IsOwnedThread(parent.State, master))
        {
            throw new InvalidOperationException("Select your single-node supervised or read-only conversation.");
        }

        var state = parent.State;
        requireWorkspace(master, state.FindFolder(state.Leader));
        lock (_gate)
        {
            if (_tasks.GetValueOrDefault(order.TaskId) != parent || parent.End == TaskEnd.TakenOver)
            {
                throw new InvalidOperationException("The conversation moved.");
            }

            if (FindOrder(master, order) is { } existing)
            {
                return existing;
            }

            if (!CanAppend(state, queue))
            {
                throw new InvalidOperationException("Check the current turn and queue before continuing.");
            }

            var item = order with
            {
                SharedMemory = state.Request.SharedMemory,
                AllowCloudMemory = state.Request.AllowCloudMemory,
                Budget = state.Request.Budget,
            };
            state.SetQueue([.. state.Queue, item]);
            _queues.Keep(state);
        }

        if (parent.Log.Phase.IsFinished)
        {
            GoOn(parent);
        }

        lock (_gate)
        {
            return FindOrder(master, order) ?? throw new InvalidOperationException("Order was replaced.");
        }
    }

    /// <summary>Checks the user-controlled fields of a retained order.</summary>
    /// <param name="request">The launched task.</param>
    /// <param name="order">The retried order.</param>
    /// <returns>Whether the prompt and emulator scope still agree.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool SameOrder(TaskRequest request, QueuedTask order) => request.Prompt == order.Prompt && request.Device == order.Device;

    /// <summary>Checks whether a new order may be appended.</summary>
    /// <param name="state">Queue owner.</param>
    /// <param name="queue">Allow a busy parent.</param>
    /// <returns>Whether the requested operation is available.</returns>
    private static bool CanAppend(TaskState state, bool queue)
    {
        const int limit = 100;
        return !state.IsFollowed && state.Queue.Length < limit && (!state.IsFinished || state.End.Phase == RunPhase.Completed)
            && (queue || (state.IsFinished && state.Queue.Length == 0));
    }

    /// <summary>Restricts the command to a local, owned conversation.</summary>
    /// <param name="state">Retained conversation.</param>
    /// <param name="master">Authenticated identity.</param>
    /// <returns>Whether it can be continued.</returns>
    private bool IsOwnedThread(TaskState state, string master) =>
        state.Active >= 0 && SameMaster(master, state.MemoryMaster)
        && state.Request.BotId == Guid.Empty && state.Request.ExternalClient == Guid.Empty && state.Request.Orchestrators.Length == 1
        && state.Request.Workers.Length == 0 && state.Leader.HostId == _selfId
        && state.Leader.Permission is PermissionLevel.ReadOnly or PermissionLevel.Supervised;

    /// <summary>Finds an accepted order even after the queue moved to a later turn.</summary>
    /// <param name="master">Owner identity.</param>
    /// <param name="order">Expected order.</param>
    /// <returns>The child, an empty identifier if queued, or null for a new order.</returns>
    /// <exception cref="InvalidOperationException">A different request used the order.</exception>
    private Guid? FindOrder(string master, QueuedTask order)
    {
        foreach (var task in _tasks.Values)
        {
            var state = task.State;
            if (!SameMaster(master, state.MemoryMaster))
            {
                continue;
            }

            var request = state.Request;
            if (request.OrderId == order.Id)
            {
                return SameOrder(request, order) && Follows(request, order.TaskId)
                    ? request.TaskId
                    : throw new InvalidOperationException("Order already used.");
            }

            if (Array.Find(state.Queue, item => item.Id == order.Id) is { } queued)
            {
                return queued.Prompt == order.Prompt && queued.TaskId == order.TaskId && queued.Device == order.Device
                    ? Guid.Empty
                    : throw new InvalidOperationException("Queued order differs.");
            }
        }

        return null;
    }

    /// <summary>Walks retained predecessors with a bound for malformed chains.</summary>
    /// <param name="request">Successor.</param>
    /// <param name="parent">Original queue owner.</param>
    /// <returns>Whether this order belongs to that conversation.</returns>
    private bool Follows(TaskRequest request, Guid parent)
    {
        for (var remaining = _tasks.Count; remaining > 0 && _tasks.TryGetValue(request.PreviousId, out var previous); remaining--)
        {
            if (request.PreviousId == parent)
            {
                return true;
            }

            request = previous.State.Request;
        }

        return false;
    }
}
