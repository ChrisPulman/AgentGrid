// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Security;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.App.ViewModels;

/// <summary>Separates installed virtual devices from the authorized live inventory.</summary>
internal sealed partial class TestDevicesViewModel
{
    /// <summary>Gets whether installed devices on this computer are relevant.</summary>
    public bool ShowLocal => nodes.Count == 0 || IsLocalHost;

    /// <summary>Gets whether the current endpoint is the Master's own local node.</summary>
    public bool IsLocalHost => Local is not null && Host is not null && nodes.TryGetValue(Host, out var endpoint)
        && endpoint.Fingerprint == Local.Endpoint.Fingerprint && Secrets.AreEqual(endpoint.Token, Local.Endpoint.Token);

    /// <summary>Gets the current local owner's decision.</summary>
    public bool LocalAllowed { get; private set => Set(ref field, value); }

    /// <summary>Gets the virtual device profiles, including those that are switched off.</summary>
    public string Installed { get; private set => Set(ref field, value); } = "Choose Discover devices to check this computer.";

    /// <summary>Gets the local node, if this Master has one.</summary>
    internal LocalNode? Local { get; init; }

    /// <summary>Gets the desktop-only inventory reader.</summary>
    internal Func<CancellationToken, Task<string[]>> ReadInstalled { get; init; } = LocalEmulators.DiscoverAsync;

    /// <summary>Changes only this Master's local grant after an explicit user action.</summary>
    /// <param name="allow">The requested decision.</param>
    /// <returns>The refreshed inventory.</returns>
    internal async Task SetLocalAccessAsync(bool allow)
    {
        if (Locked || !IsLocalHost || Local is null)
        {
            return;
        }

        try
        {
            DeviceGrants.Set(Local.Folder, string.Empty, allow);
            await DiscoverAsync();
        }
        catch (Exception error) when (Handled(error))
        {
            Status = "Could not change local access. Check the node profile and its permissions.";
        }
    }

    /// <summary>Updates the local controls without granting permission.</summary>
    private void LocalChanged()
    {
        Raise(nameof(ShowLocal));
        Raise(nameof(IsLocalHost));
        LocalAllowed = IsLocalHost && DeviceGrants.Allows(Local!.Folder, Secrets.Hash(Local.Endpoint.Token));
    }

    /// <summary>Reads local names only. These are never passed to task or control endpoints.</summary>
    /// <returns>The inventory refresh.</returns>
    private async Task ScanLocalAsync()
    {
        LocalChanged();
        Installed = "Checking installed emulators…";
        var names = await ReadInstalled(_closing.Token);
        Installed = names.Length == 0 ? "No profiles found. Check your SDK or create a virtual device." : string.Join(Environment.NewLine, names);
    }
}
