// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates independent Master projects, preserving their existing project and host identities.</summary>
internal sealed partial class ProjectGroupManager : ViewModel
{
    /// <summary>The Master routing task and review actions.</summary>
    private readonly MainViewModel _main;

    /// <summary>The private local settings.</summary>
    private readonly ProjectGroupStore _store;

    /// <summary>The local node.</summary>
    private readonly HostViewModel _host;

    /// <summary>The local node identity.</summary>
    private readonly Guid _hostId;

    /// <summary>Cancellation for the current sequence.</summary>
    private CancellationTokenSource? _cancel;

    /// <summary>Initializes a new instance of the <see cref="ProjectGroupManager"/> class.</summary>
    /// <param name="main">The active Master.</param>
    /// <param name="store">The private group registry.</param>
    /// <param name="host">The local node.</param>
    /// <param name="hostId">The local node identity.</param>
    internal ProjectGroupManager(MainViewModel main, ProjectGroupStore store, HostViewModel host, Guid hostId)
    {
        _main = main;
        _store = store;
        _host = host;
        _hostId = hostId;
        Groups = _store.Load();
        Selected = Array.Find(Groups, group => Array.IndexOf(group.Projects, main.Projects.Selected.Info.Id) >= 0);
        if (Selected is null)
        {
            NewGroup();
        }
    }

    /// <summary>Gets the action review.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets the destination project for prompt references.</summary>
    public string CurrentProject => _main.Projects.Selected.Name;

    /// <summary>Gets the saved groups.</summary>
    public ProjectGroup[] Groups { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the selected group.</summary>
    public ProjectGroup? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value) || value is null)
            {
                return;
            }

            Show(value);
        }
    }

    /// <summary>Gets or sets the group name.</summary>
    public string Name { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the task branch.</summary>
    public string Branch { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the available and retained project identities.</summary>
    public GroupRoot[] Roots { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the latest aggregate result.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether an operation is in progress.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Prepares a group containing the current project.</summary>
    internal void NewGroup()
    {
        Selected = null;
        Show(new(Guid.Empty, string.Empty, [_main.Projects.Selected.Info.Id], string.Empty));
        Status = "Select at least two local projects and name the group.";
    }

    /// <summary>Saves explicit root membership without changing files.</summary>
    internal void Save()
    {
        try
        {
            var members = Members();
            var group = new ProjectGroup(Selected?.Id ?? Guid.NewGuid(), Name.Trim(), members, Branch.Trim());
            _store.Save(group);
            Groups = _store.Load();
            Selected = Array.Find(Groups, item => item.Id == group.Id);
            Status = "Group saved. Refresh to inspect branches and checkpoints.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
        }
    }

    /// <summary>Removes only the private grouping metadata.</summary>
    internal void Remove()
    {
        if (Selected is not { } group)
        {
            return;
        }

        var text = $"Remove {group.Name}? Projects, branches and files stay. This group’s checkpoint history will no longer be available here.";
        Confirm.Ask("Remove project group?", text, "Remove group", () =>
        {
            try
            {
                _store.Remove(group.Id);
                Groups = _store.Load();
                NewGroup();
                Status = "Group removed. All project folders retained.";
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Status = error.Message;
            }
        });
    }

    /// <summary>Loads members and keeps missing projects visible for repair.</summary>
    /// <param name="group">The selected group or new draft.</param>
    private void Show(ProjectGroup group)
    {
        Name = group.Name;
        Branch = group.Branch;
        var rows = new List<GroupRoot>();
        var remaining = new HashSet<Guid>(group.Projects);
        foreach (var project in _main.Projects.Items)
        {
            if (project.IsNone)
            {
                continue;
            }

            var info = project.Info;
            var path = info.FindFolder(_hostId);
            var included = remaining.Remove(info.Id);
            if (included || path.Length > 0)
            {
                rows.Add(new(info.Id, info.Name, path) { Included = included });
            }
        }

        foreach (var id in remaining)
        {
            rows.Add(new(id, $"Missing project {id:N}", string.Empty) { Included = true });
        }

        Roots = [.. rows];
        Status = "Refresh to read the current branch and checkpoint for each root.";
    }

    /// <summary>Collects the chosen stable project IDs.</summary>
    /// <returns>The exact project set.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Guid[] Members() => Array.ConvertAll(Array.FindAll(Roots, static root => root.Included), static root => root.Id);
}
