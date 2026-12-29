// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Coordinates worker selection across all projects served by this orchestrator.</summary>
internal sealed class WorkerPool
{
    /// <summary>Protects selection and reservation without holding a lock during project or network operations.</summary>
    private readonly Lock _gate = new();

    /// <summary>Includes project copies that have not reached the remote scheduler yet.</summary>
    private readonly HashSet<Slot> _slots = [];

    /// <summary>Reserves a worker while the selection still reflects current assignments.</summary>
    /// <param name="choose">Chooses an eligible worker, or returns null when none can start.</param>
    /// <returns>A reservation for the lifetime of this attempt.</returns>
    internal Slot? Reserve(Func<NodeProfile?> choose)
    {
        lock (_gate)
        {
            if (choose() is not { } worker)
            {
                return null;
            }

            var slot = new Slot(this, worker);
            _ = _slots.Add(slot);
            return slot;
        }
    }

    /// <summary>Combines local reservations with the latest host report without charging an acknowledged run twice.</summary>
    /// <param name="worker">Candidate installation.</param>
    /// <param name="status">Host report including other orchestrators and direct work.</param>
    /// <returns>Occupied host slots and assignments to the candidate installation.</returns>
    internal (int Occupied, int Assigned) Load(NodeProfile worker, in NodeStatus status)
    {
        lock (_gate)
        {
            var host = 0;
            var pending = 0;
            var assigned = 0;
            foreach (var slot in _slots)
            {
                if (slot.Worker.HostId != worker.HostId)
                {
                    continue;
                }

                host++;
                pending += slot.IsPreparing ? 1 : 0;
                assigned += slot.Worker.IsSameNode(worker) ? 1 : 0;
            }

            return (Math.Max(host, status.Running + status.Queued + pending), assigned);
        }
    }

    /// <summary>Tracks a single assignment from project preparation through cleanup.</summary>
    /// <param name="pool">Owning orchestrator.</param>
    /// <param name="worker">Selected installation.</param>
    internal sealed class Slot(WorkerPool pool, NodeProfile worker) : IDisposable
    {
        /// <summary>Gets the selected profile.</summary>
        internal NodeProfile Worker => worker;

        /// <summary>Gets a value indicating whether the host has yet to receive the run.</summary>
        internal bool IsPreparing { get; private set; } = true;

        /// <inheritdoc/>
        public void Dispose()
        {
            lock (pool._gate)
            {
                _ = pool._slots.Remove(this);
            }
        }

        /// <summary>Marks a submitted run as eligible to appear in the host counts.</summary>
        internal void Submitted()
        {
            lock (pool._gate)
            {
                IsPreparing = false;
            }
        }
    }
}
