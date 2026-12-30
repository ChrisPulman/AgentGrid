// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Scopes emulator choices to a draft and the selected task hosts.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Formats a disambiguated paired host.</summary>
    /// <param name="host">The paired host.</param>
    /// <returns>Short display label.</returns>
    private static string DeviceHostLabel(HostViewModel host)
    {
        const int prefix = 8;
        return $"{host.Name} · {host.Saved.Id.ToString("N")[..prefix]}";
    }

    /// <summary>Resolves the exact online device host at grant time.</summary>
    /// <param name="name">Host picker label.</param>
    /// <returns>The current host identity, or empty if unavailable.</returns>
    private Guid DeviceHostId(string name)
    {
        foreach (var host in Hosts)
        {
            if (host.IsOnline && DeviceHostLabel(host) == name)
            {
                return host.Saved.Id;
            }
        }

        return Guid.Empty;
    }

    /// <summary>Creates a standalone viewer with a draft selection action.</summary>
    /// <param name="nodes">The authenticated host snapshot.</param>
    /// <param name="first">Single host, if known.</param>
    /// <returns>The device picker.</returns>
    private TestDevicesViewModel DraftDevices(Dictionary<string, NodeEndpoint> nodes, string? first)
    {
        var selected = Selected;
        var project = Projects.Selected;
        var choice = Composer.Device;
        var label = choice is not null && FindHost(choice.HostId) is { IsOnline: true } host ? DeviceHostLabel(host) : null;
        return new(nodes, Composer.AddPreview)
        {
            ReadHosts = OnlineNodes,
            Local = _deviceNode,
            Host = label ?? first,
            Previous = choice is not null && label is not null ? (label, choice.TargetId) : null,
            ChooseDraft = (name, target) =>
            {
                if (IsSending || Selected != selected || Selected?.IsActive == true || Projects.Selected != project || !nodes.TryGetValue(name, out var endpoint))
                {
                    return false;
                }

                foreach (var item in Hosts)
                {
                    if (!item.IsOnline || DeviceHostLabel(item) != name || item.Saved.ToEndpoint().Fingerprint != endpoint.Fingerprint)
                    {
                        continue;
                    }

                    Composer.Device = new(item.Saved.Id, target);
                    return true;
                }

                return false;
            },
        };
    }

    /// <summary>Verifies the task can run on the requested device host.</summary>
    /// <param name="device">Draft preference.</param>
    /// <param name="line">Orchestrators available to this task.</param>
    /// <returns>Whether an eligible host participates.</returns>
    private bool CanReachDevice(TaskDevice device, NodeProfile[] line)
    {
        if (FindHost(device.HostId) is not { IsOnline: true } host)
        {
            return false;
        }

        var workers = ListWorkers();
        foreach (var node in host.Nodes)
        {
            if (!node.Agent.IsHosted && node.IsReady && (Array.Exists(line, Matches) || Array.Exists(workers, Matches)))
            {
                return true;
            }

            bool Matches(NodeProfile profile) => profile.HostId == device.HostId && profile.InstallationId == node.InstallationId;
        }

        return false;
    }
}
