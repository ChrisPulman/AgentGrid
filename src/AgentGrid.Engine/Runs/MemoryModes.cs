// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Runs;

/// <summary>Stores task-local transport information without credentials or user data.</summary>
internal sealed class MemoryModes
{
    /// <summary>Synchronizes worker updates with checkpoint snapshots.</summary>
    private readonly Lock _gate = new();

    /// <summary>Last route by host and installation.</summary>
    private readonly Dictionary<(Guid Host, string Installation), MemoryRoute> _routes = [];

    /// <summary>Gets the latest transport per installation for task recovery.</summary>
    public MemoryRoute[] Routes
    {
        get
        {
            lock (_gate)
            {
                return [.. _routes.Values];
            }
        }

        init
        {
            foreach (var route in value ?? [])
            {
                _routes[(route.Host, route.Installation)] = route;
            }
        }
    }

    /// <summary>Records the selected installation before provider output can arrive.</summary>
    /// <param name="host">Executing host.</param>
    /// <param name="agent">Current catalog entry.</param>
    /// <param name="hostName">Display name at selection.</param>
    internal void Select(Guid host, AgentInstallation agent, string hostName)
    {
        lock (_gate)
        {
            _routes[(host, agent.Id)] = new(host, agent.Id, agent.Kind, agent.IsHosted, null, hostName);
        }
    }

    /// <summary>Records only recognized transport reports.</summary>
    /// <param name="host">Executing host.</param>
    /// <param name="request">Physical run.</param>
    /// <param name="activity">Received event.</param>
    internal void Observe(Guid host, RunRequest request, in RunActivity activity)
    {
        if (!request.SharedMemory || activity is not { Title: MemoryServer.Transport, Detail: MemoryServer.Native or MemoryServer.Mediated, Child: null })
        {
            return;
        }

        lock (_gate)
        {
            var key = (host, request.InstallationId);
            if (_routes.TryGetValue(key, out var route))
            {
                _routes[key] = route with { Native = activity.Detail == MemoryServer.Native };
            }
        }
    }

    /// <summary>Looks up a single installation on the selected host.</summary>
    /// <param name="profile">Configured provider.</param>
    /// <returns>Last observed transport, if available.</returns>
    internal MemoryRoute? Find(NodeProfile profile)
    {
        lock (_gate)
        {
            return _routes.GetValueOrDefault((profile.HostId, profile.InstallationId));
        }
    }
}
