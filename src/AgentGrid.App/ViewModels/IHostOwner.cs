// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Network;

namespace AgentGrid.App.ViewModels;

/// <summary>Handles what happens to hosts.</summary>
internal interface IHostOwner
{
    /// <summary>Gets the private network of this computer.</summary>
    ITailnet Tailnet { get; }

    /// <summary>Gets what finds a host again when its address has changed, or <see langword="null"/>.</summary>
    INodeSearch? Search { get; }

    /// <summary>Gets what sends a message with a command to a session in the cloud and returns what went wrong.</summary>
    Func<string, string, Task<string>> Wake { get; }

    /// <summary>Finds what the master remembers about a node.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="installationId">The agent on the host.</param>
    /// <returns>How the grid uses the node, or <see langword="null"/> when it is new.</returns>
    NodeSetup? FindSetup(Guid hostId, string installationId);

    /// <summary>Handles a change of any node.</summary>
    void OnNodesChanged();

    /// <summary>Handles a host that was connected.</summary>
    void OnHostOnline();

    /// <summary>Handles what a host tells about the scheduled tasks it starts.</summary>
    /// <param name="host">The host.</param>
    /// <param name="tasks">The tasks as the host knows them.</param>
    /// <param name="isFirst">Whether the host has just been connected.</param>
    void OnAgenda(HostViewModel host, ScheduledTask[] tasks, bool isFirst);

    /// <summary>Handles a host whose disk space runs out, or is there again.</summary>
    /// <param name="host">The host.</param>
    void OnDiskChanged(HostViewModel host);

    /// <summary>Compares the version of a host that was connected with the one of this program.</summary>
    /// <param name="host">The host.</param>
    /// <param name="version">Its version.</param>
    void CheckVersion(HostViewModel host, string version);

    /// <summary>Brings the version of this program to a host.</summary>
    /// <param name="host">The host.</param>
    /// <param name="wish">What the user wants.</param>
    void Update(HostUpdateViewModel host, UpdateWish wish);

    /// <summary>Remembers where a host is now.</summary>
    /// <param name="saved">The host.</param>
    void Save(SavedHost saved);

    /// <summary>Removes a host.</summary>
    /// <param name="host">The host.</param>
    void Remove(HostViewModel host);
}
