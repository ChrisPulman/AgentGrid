// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes project group operations through the existing local project identities.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Loads local project groups for this Master.</summary>
    /// <returns>The group manager.</returns>
    /// <exception cref="IOException">The local computer is unavailable.</exception>
    internal ProjectGroupManager ManageGroups()
    {
        var id = FindLocalId();
        var host = FindHost(id) ?? throw new IOException("Connect the local node to manage project groups.");
        return new(this, new ProjectGroupStore(_store.Folder), host, id);
    }

    /// <summary>Rejects a file or branch operation while the checkout is in use.</summary>
    /// <param name="id">The local project.</param>
    /// <param name="root">The checkout path.</param>
    /// <param name="host">The local node.</param>
    /// <exception cref="IOException">Active tasks, queued work, project operations or unsaved files preclude the operation.</exception>
    internal void RequireIdleRoot(Guid id, string root, Guid host)
    {
        foreach (var thread in Threads)
        {
            if (thread.Project is not { } project || !(thread.IsActive || thread.Queue.HasItems))
            {
                continue;
            }

            if (project.Id == id || WorktreeValidation.Paths.Equals(project.FindFolder(host), root))
            {
                throw new IOException("Finish running and queued tasks before changing this root.");
            }
        }

        CheckGroupEditors(root, host);
    }

    /// <summary>Routes the ordinary review, commit and pull request controls to one exact checkout.</summary>
    /// <param name="project">The chosen project.</param>
    /// <param name="host">The local node.</param>
    internal void OpenGroupRoot(ProjectViewModel project, Guid host)
    {
        if (Projects.Selected != project)
        {
            StartNew();
            Projects.Selected = project;
        }

        foreach (var place in project.Places)
        {
            if (place.HostId != host)
            {
                continue;
            }

            project.Place = place;
            break;
        }
    }

    /// <summary>Checks open editors and active project commands for this folder.</summary>
    /// <param name="root">The selected group member.</param>
    /// <param name="host">The local node.</param>
    /// <exception cref="IOException">A command is active or edits are pending.</exception>
    private void CheckGroupEditors(string root, Guid host)
    {
        foreach (var project in Projects.Items)
        {
            if (!WorktreeValidation.Paths.Equals(project.Info.FindFolder(host), root))
            {
                continue;
            }

            if (project.IsBusy || (_boards.TryGetValue(project.Info.Id, out var board) && board.Dirty))
            {
                throw new IOException("Finish project operations and save editor changes before continuing.");
            }
        }
    }
}
