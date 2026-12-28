// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes development checkouts into the ordinary project and task lifecycle.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Loads the registry of the source checkout, even when opened from a child.</summary>
    /// <param name="project">The selected project.</param>
    /// <returns>The manager of this project's local worktrees.</returns>
    /// <exception cref="IOException">No local project is available.</exception>
    internal WorktreeManager ManageWorktrees(ProjectViewModel project)
    {
        var id = FindLocalId();
        var folder = project.Info.FindFolder(id);
        if (FindHost(id) is not { } host || string.IsNullOrEmpty(folder))
        {
            throw new IOException("Add a local folder to the project before managing worktrees on this computer.");
        }

        var store = new WorktreeStore(_store.Folder);
        var entry = store.Find(folder);
        return new(this, host, store, entry?.Root ?? folder, entry);
    }

    /// <summary>Starts a new task context pinned to the exact linked checkout.</summary>
    /// <param name="entry">The validated worktree.</param>
    internal void OpenWorktree(WorktreeEntry entry)
    {
        StartNew();
        Projects.Open(new(entry.Id, entry.Branch, string.Empty, [new(FindLocalId(), entry.Target)]));
    }

    /// <summary>Refuses to detach a checkout with active work or unsaved editor buffers.</summary>
    /// <param name="entry">The worktree being archived or removed.</param>
    /// <exception cref="IOException">The checkout is still in use.</exception>
    internal void RequireIdleWorktree(WorktreeEntry entry)
    {
        var host = FindLocalId();
        foreach (var thread in Threads)
        {
            if (UsesCheckout(thread.Project, entry, host) && (thread.IsActive || thread.Queue.HasItems))
            {
                throw new IOException("Finish the running or queued tasks before archiving this worktree.");
            }
        }

        foreach (var item in Projects.Items)
        {
            if (UsesCheckout(item.Info, entry, host) && _boards.TryGetValue(item.Info.Id, out var board) && board.Dirty)
            {
                throw new IOException("Save or revert the open worktree edits before archiving.");
            }
        }
    }

    /// <summary>Closes live resources without deleting conversations or repository files.</summary>
    /// <param name="entry">The checked checkout.</param>
    /// <returns>The shutdown operation.</returns>
    internal async Task DetachWorktreeAsync(WorktreeEntry entry)
    {
        RequireIdleWorktree(entry);
        var host = FindLocalId();
        ProjectViewModel[] known = [.. Projects.Items];
        foreach (var item in known)
        {
            if (!UsesCheckout(item.Info, entry, host))
            {
                continue;
            }

            if (_boards.Remove(item.Info.Id, out var board))
            {
                await board.ShutdownAsync();
            }

            var selected = Projects.Selected == item;
            Projects.Remove(item.Info);
            if (!selected)
            {
                continue;
            }

            StartNew();
            Projects.Open(new(Guid.NewGuid(), Path.GetFileName(entry.Root), string.Empty, [new(host, entry.Root)]));
        }
    }

    /// <summary>Matches either a durable project identity or a previously opened checkout path.</summary>
    /// <param name="project">The project reference.</param>
    /// <param name="entry">The linked checkout.</param>
    /// <param name="host">The local node.</param>
    /// <returns>Whether the project refers to the checkout.</returns>
    private static bool UsesCheckout(ProjectInfo? project, WorktreeEntry entry, Guid host) =>
        project is not null && (project.Id == entry.Id || WorktreeValidation.Paths.Equals(project.FindFolder(host), entry.Target));
}
