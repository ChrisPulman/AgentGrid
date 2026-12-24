// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Knows the user's projects and which one is open.</summary>
internal sealed class ProjectListViewModel : ViewModel
{
    /// <summary>Gives access to the hosts and the settings.</summary>
    private readonly IProjectOwner _owner;

    /// <summary>The open project.</summary>
    private ProjectViewModel _selected;

    /// <summary>Initializes a new instance of the <see cref="ProjectListViewModel"/> class.</summary>
    /// <param name="owner">Gives access to the hosts and the settings.</param>
    /// <param name="projects">The projects.</param>
    /// <param name="selected">The one that was open.</param>
    public ProjectListViewModel(IProjectOwner owner, ProjectInfo[] projects, Guid selected)
    {
        _owner = owner;
        Finder = new(owner, Add);
        Items = [new(new(Guid.Empty, string.Empty, string.Empty, []), owner, Save)];
        foreach (var project in projects)
        {
            Items.Add(new(project, owner, Save));
        }

        _selected = Find(selected);
        _ = _selected.OpenAsync();
    }

    /// <summary>Gets the projects. The first one stands for work without a project.</summary>
    public ObservableCollection<ProjectViewModel> Items { get; }

    /// <summary>Gets the part that adds projects.</summary>
    public ProjectFinderViewModel Finder { get; }

    /// <summary>Gets or sets the open project.</summary>
    public ProjectViewModel Selected
    {
        get => _selected;
        set
        {
            // A list that is being rebuilt has no selection for a moment.
            if (value is null || !Set(ref _selected, value))
            {
                return;
            }

            _ = value.OpenAsync();
            Save();
        }
    }

    /// <summary>Finds a project.</summary>
    /// <param name="id">The project.</param>
    /// <returns>The project, or the entry for no project.</returns>
    internal ProjectViewModel Find(Guid id)
    {
        foreach (var item in Items)
        {
            if (item.Info.Id == id)
            {
                return item;
            }
        }

        return Items[0];
    }

    /// <summary>Takes the open project off the list. Its files stay.</summary>
    internal void Remove()
    {
        var project = Selected;
        if (project.IsNone)
        {
            return;
        }

        Selected = Items[0];
        _ = Items.Remove(project);
        Save();
    }

    /// <summary>Adds a project, or a further host to a project with the same remote.</summary>
    /// <param name="project">The project.</param>
    private void Add(ProjectInfo project)
    {
        var folder = project.Folders[0];
        foreach (var item in Items)
        {
            var isSame = item.Info.FindFolder(folder.HostId) == folder.Path || (project.Remote.Length > 0 && item.Info.Remote == project.Remote);
            if (item.IsNone || !isSame)
            {
                continue;
            }

            item.AddFolder(folder);
            Selected = item;
            return;
        }

        Items.Add(new(project, _owner, Save));
        Selected = Items[^1];
    }

    /// <summary>Keeps the projects.</summary>
    private void Save()
    {
        var projects = new List<ProjectInfo>(Items.Count);
        foreach (var item in Items)
        {
            if (!item.IsNone)
            {
                projects.Add(item.Info);
            }
        }

        _owner.SaveProjects([.. projects], Selected.Info.Id);
    }
}
