// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Resolves a group row back to one specific local project.</summary>
internal sealed partial class ProjectGroupManager
{
    /// <summary>Switches the Master to the root's existing project tools.</summary>
    /// <param name="root">The destination.</param>
    /// <returns>Whether the window can close.</returns>
    internal bool Open(GroupRoot root)
    {
        try
        {
            _ = Saved(root);
            var project = Resolve(root);
            _main.OpenGroupRoot(project, _hostId);
            return true;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
            return false;
        }
    }

    /// <summary>Returns the exact source for the existing reference picker.</summary>
    /// <param name="root">The selected source.</param>
    /// <returns>The chosen project location and node link.</returns>
    internal (PlaceViewModel Place, NodeLink Link) ReferenceSource(GroupRoot root)
    {
        _ = Saved(root);
        _ = Resolve(root);
        return (new(_hostId, _host.Name, root.Path), _host.Link);
    }

    /// <summary>Adds reviewed context to the current project without navigating away.</summary>
    /// <param name="root">The chosen source.</param>
    /// <param name="reference">The exact reviewed reference.</param>
    internal void Attach(GroupRoot root, ProjectReference reference)
    {
        _main.AttachGroupReference(Saved(root).Id, root.Id, reference);
        Status = $"Added {reference.Label} from {root.Name} to the prompt for {CurrentProject}.";
    }

    /// <summary>Compares a fresh registry read with the reviewed group.</summary>
    /// <param name="stored">The current saved state.</param>
    /// <param name="group">The reviewed state.</param>
    /// <returns>Whether all membership and operation fields match.</returns>
    private static bool Matches(ProjectGroup? stored, ProjectGroup group) =>
        stored is not null && stored.Branch == group.Branch && stored.Name == group.Name && stored.Projects.AsSpan().SequenceEqual(group.Projects);

    /// <summary>Validates durable membership before every operation.</summary>
    /// <param name="root">An optional individual member.</param>
    /// <returns>The reviewed group.</returns>
    /// <exception cref="IOException">The editor or stored group changed.</exception>
    private ProjectGroup Saved(GroupRoot? root = null)
    {
        if (Selected is not { } group || group.Name != Name.Trim() || group.Branch != Branch.Trim() || !new HashSet<Guid>(group.Projects).SetEquals(Members()))
        {
            throw new IOException("Save the group and its project selection first.");
        }

        if (root is not null && (!root.Included || Array.IndexOf(Roots, root) < 0))
        {
            throw new IOException("Choose a project included in this group.");
        }

        var stored = Array.Find(_store.Load(), item => item.Id == group.Id);
        if (!Matches(stored, group))
        {
            throw new IOException("The saved group changed. Reopen project groups before continuing.");
        }

        return group;
    }

    /// <summary>Checks the project's current mapping and local availability.</summary>
    /// <param name="root">The chosen row.</param>
    /// <returns>The live project.</returns>
    /// <exception cref="IOException">The project or local connection changed.</exception>
    private ProjectViewModel Resolve(GroupRoot root)
    {
        var project = _main.Projects.Find(root.Id);
        if (!_host.IsOnline || !root.Available || project.IsNone || project.Info.FindFolder(_hostId) != root.Path || !Directory.Exists(root.Path))
        {
            throw new IOException("Reconnect the local node and check this project's folder mapping.");
        }

        return project;
    }
}
