// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Trackers;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Resolves issue links within the current Master profile.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates the project-specific note store.</summary>
    /// <param name="project">Selected project.</param>
    /// <returns>Issue draft store.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal TrackerStore TrackerNotes(ProjectInfo project) => new(_store.Folder, project.Id);

    /// <summary>Lists active worktrees from the selected repository.</summary>
    /// <param name="project">Selected project.</param>
    /// <returns>Known local checkouts.</returns>
    internal WorktreeEntry[] TrackerTrees(ProjectInfo project)
    {
        var folder = project.FindFolder(FindLocalId());
        if (folder.Length == 0)
        {
            return [];
        }

        var store = new WorktreeStore(_store.Folder);
        var root = store.Find(folder)?.Root ?? folder;
        return Array.FindAll(store.Entries(root), static tree => !tree.Removed && !tree.Archived && Directory.Exists(tree.Target));
    }

    /// <summary>Verifies a linked worktree again immediately before launching.</summary>
    /// <param name="project">Selected project.</param>
    /// <param name="tree">Proposed local checkout.</param>
    /// <returns>Project pinned to this checkout.</returns>
    /// <exception cref="IOException">The checkout was removed or changed.</exception>
    internal ProjectInfo TrackerProject(ProjectInfo project, WorktreeEntry? tree)
    {
        if (tree is null)
        {
            return project;
        }

        if (!Array.Exists(TrackerTrees(project), entry => entry.Id == tree.Id && entry.Target == tree.Target && entry.Branch == tree.Branch))
        {
            throw new IOException("The worktree changed. Reopen planning to choose a current checkout.");
        }

        return new(tree.Id, tree.Branch, string.Empty, [new(FindLocalId(), tree.Target)]);
    }
}
