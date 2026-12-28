// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Remote;

namespace AgentGrid.App.ViewModels;

/// <summary>Registers paired hosts and manages their approved transports.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Gets the managed WSL and SSH sessions.</summary>
    public RemoteManager Remotes { get; }

    /// <summary>Adds a paired host. One that is known is replaced.</summary>
    /// <param name="saved">The host.</param>
    private void Add(SavedHost saved)
    {
        if (FindHost(saved.Id) is { IsLocal: false } known)
        {
            Remotes.Stop(known.Saved.Id);
            _ = Hosts.Remove(known);
            _ = known.DisposeAsync().AsTask();
        }

        Change(known => known with { Hosts = [.. Array.FindAll(_settings.Hosts, host => host.Id != saved.Id), saved] });
        Hosts.Add(CreateHost(saved, isLocal: false));
    }
}
