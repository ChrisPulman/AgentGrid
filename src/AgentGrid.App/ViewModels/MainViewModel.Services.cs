// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Forwarding;

namespace AgentGrid.App.ViewModels;

/// <summary>Scopes browser services to the selected project.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Shared across service windows until the Master shuts down.</summary>
    private WorkspaceServices? _services;

    /// <summary>Gets the service manager for this Master.</summary>
    public WorkspaceServices Services => _services ??= new(_store.Folder, ServiceTargets, id => FindHost(id)?.Saved.ToEndpoint()) { Local = _deviceNode };

    /// <summary>Collects connected nodes with a registered workspace.</summary>
    /// <returns>Eligible workspace locations.</returns>
    private WorkspaceTarget[] ServiceTargets()
    {
        List<WorkspaceTarget> targets = [];
        if (!Projects.Selected.IsNone)
        {
            foreach (var folder in Projects.Selected.Info.Folders)
            {
                if (FindHost(folder.HostId) is { IsOnline: true, Saved.Cloud.Length: 0 } host && !string.IsNullOrWhiteSpace(folder.Path))
                {
                    targets.Add(new(folder.HostId, host.Name, folder.Path) { ProjectId = Projects.Selected.Info.Id });
                }
            }
        }

        return [.. targets];
    }
}
