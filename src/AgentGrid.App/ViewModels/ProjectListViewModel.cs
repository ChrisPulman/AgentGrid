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
            if (value is null || _selected == value)
            {
                return;
            }

            _selected = value;
            _ = value.OpenAsync();
            Raise(nameof(Selected));
            Save();
        }
    }

    /// <summary>Checks whether two projects are the same folder or repository.</summary>
    /// <param name="left">One project.</param>
    /// <param name="right">The other one.</param>
    /// <returns>Whether they are.</returns>
    internal static bool IsSame(ProjectInfo left, ProjectInfo right) =>
        (right.Remote.Length > 0 && left.Remote == right.Remote) || Array.Exists(right.Folders, folder => left.FindFolder(folder.HostId) == folder.Path);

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

    /// <summary>Finds the project that a task belongs to, also when the user opened the same folder or repository again.</summary>
    /// <param name="project">The project of the task.</param>
    /// <returns>The project, or <see langword="null"/> when it is not on the list.</returns>
    internal ProjectViewModel? FindSame(ProjectInfo project)
    {
        ProjectViewModel? same = null;
        foreach (var item in Items)
        {
            if (item.IsNone)
            {
                continue;
            }

            if (item.Info.Id == project.Id)
            {
                return item;
            }

            same ??= IsSame(item.Info, project) ? item : null;
        }

        return same;
    }

    /// <summary>Opens the project of a task. One that was taken off the list comes back.</summary>
    /// <param name="project">The project, or <see langword="null"/> when the task has none.</param>
    internal void Open(ProjectInfo? project)
    {
        if (project is null)
        {
            Selected = Items[0];
            return;
        }

        if (FindSame(project) is not { } item)
        {
            item = new(project, _owner, Save);
            Items.Add(item);
        }

        Selected = item;
    }

    /// <summary>Takes a project off the list. Its files stay.</summary>
    /// <param name="info">The project.</param>
    internal void Remove(ProjectInfo info)
    {
        if (FindSame(info) is not { } project)
        {
            return;
        }

        if (Selected == project)
        {
            Selected = Items[0];
        }

        if (_owner is MainViewModel main)
        {
            main.ReleaseWorkspace(project.Info.Id);
        }

        _ = Items.Remove(project);
        Save();
    }

    /// <summary>Adds a project, or a further host to a project with the same remote.</summary>
    /// <param name="project">The project.</param>
    private void Add(ProjectInfo project)
    {
        FindSame(project)?.AddFolder(project.Folders[0]);
        Open(project);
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
