// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows the tasks under the names of their projects.</summary>
/// <param name="projects">The user's projects, which give the order.</param>
/// <param name="owner">Does what the user chooses.</param>
internal sealed class TaskListViewModel(ProjectListViewModel projects, ITaskOwner owner) : ViewModel
{
    /// <summary>The group of each task.</summary>
    private readonly Dictionary<ThreadViewModel, TaskGroupViewModel> _places = [];

    /// <summary>The task that is shown.</summary>
    private ThreadViewModel? _selected;

    /// <summary>Gets all tasks, newest first.</summary>
    public ObservableCollection<ThreadViewModel> Threads { get; } = [];

    /// <summary>Gets the groups in the order of the projects. Tasks without a project come first.</summary>
    public ObservableCollection<TaskGroupViewModel> Groups { get; } = [];

    /// <summary>Gets a value indicating whether there is no task yet.</summary>
    public bool IsEmpty => Threads.Count == 0;

    /// <summary>Gets what does the choices of the user.</summary>
    public ITaskOwner Owner => owner;

    /// <summary>Shows a new task.</summary>
    /// <param name="thread">The task.</param>
    internal void Add(ThreadViewModel thread)
    {
        Threads.Insert(0, thread);
        Raise(nameof(IsEmpty));
        Arrange();
    }

    /// <summary>Shows a task and opens its project.</summary>
    /// <param name="thread">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Open(ThreadViewModel thread) => owner.Open(thread);

    /// <summary>Ends the change of a name.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="isKept">Whether to use what the user wrote.</param>
    internal void EndRename(ThreadViewModel thread, bool isKept)
    {
        if (thread.EndRename(isKept))
        {
            owner.SaveTitle(thread);
        }
    }

    /// <summary>Takes a task off the list.</summary>
    /// <param name="thread">The task.</param>
    internal void Remove(ThreadViewModel thread)
    {
        _ = Threads.Remove(thread);
        if (_places.Remove(thread, out var group))
        {
            group.Remove(thread);
        }

        Raise(nameof(IsEmpty));
        Arrange();
    }

    /// <summary>Removes the open project after a question.</summary>
    internal void RemoveProject()
    {
        if (!projects.Selected.IsNone)
        {
            owner.Remove(projects.Selected.Info);
        }
    }

    /// <summary>Lists the tasks of a project.</summary>
    /// <param name="projectId">The project.</param>
    /// <returns>The tasks.</returns>
    internal ThreadViewModel[] ListTasks(Guid projectId)
    {
        foreach (var group in Groups)
        {
            if (group.ProjectId == projectId)
            {
                return [.. group.Threads];
            }
        }

        return [];
    }

    /// <summary>Marks a task in its group.</summary>
    /// <param name="thread">The task, or <see langword="null"/>.</param>
    internal void Select(ThreadViewModel? thread)
    {
        _selected = thread;
        foreach (var group in Groups)
        {
            group.Select(thread);
        }
    }

    /// <summary>Puts every task under its project, after the tasks or the projects have changed.</summary>
    internal void Arrange()
    {
        foreach (var thread in Threads)
        {
            Place(thread);
        }

        for (var index = Groups.Count - 1; index >= 0; index--)
        {
            if (Groups[index].Threads.Count == 0)
            {
                Groups.RemoveAt(index);
            }
        }

        Sort();
        Select(_selected);
    }

    /// <summary>Puts a task under its project.</summary>
    /// <param name="thread">The task.</param>
    private void Place(ThreadViewModel thread)
    {
        // The user may have opened the same folder or repository again, which makes it another project with the same tasks.
        var project = thread.Project is { } known ? projects.FindSame(known)?.Info ?? FindShown(known) ?? known : null;
        var group = FindGroup(project?.Id ?? Guid.Empty);
        group.Show(project);
        if (_places.TryGetValue(thread, out var last))
        {
            if (last == group)
            {
                return;
            }

            last.Remove(thread);
        }

        _places[thread] = group;
        group.Insert(CountNewer(group, thread), thread);
    }

    /// <summary>Finds a project that is not on the user's list among the groups.</summary>
    /// <param name="project">The project of a task.</param>
    /// <returns>The same project as the group knows it, or <see langword="null"/>.</returns>
    private ProjectInfo? FindShown(ProjectInfo project)
    {
        foreach (var group in Groups)
        {
            if (group.Project is { } shown && (shown.Id == project.Id || ProjectListViewModel.IsSame(shown, project)))
            {
                return shown;
            }
        }

        return null;
    }

    /// <summary>Counts the tasks of a group that are newer than another one.</summary>
    /// <param name="group">The group.</param>
    /// <param name="thread">The other one.</param>
    /// <returns>The number.</returns>
    private int CountNewer(TaskGroupViewModel group, ThreadViewModel thread)
    {
        var count = 0;
        foreach (var other in Threads)
        {
            if (other == thread)
            {
                break;
            }

            count += group.Threads.Contains(other) ? 1 : 0;
        }

        return count;
    }

    /// <summary>Finds the group of a project.</summary>
    /// <param name="projectId">The project.</param>
    /// <returns>The group, which is a new one when the project had no task yet.</returns>
    private TaskGroupViewModel FindGroup(Guid projectId)
    {
        foreach (var group in Groups)
        {
            if (group.ProjectId == projectId)
            {
                return group;
            }
        }

        Groups.Add(new(projectId, owner.Open));
        return Groups[^1];
    }

    /// <summary>Puts the groups in order.</summary>
    private void Sort()
    {
        for (var index = 1; index < Groups.Count; index++)
        {
            var target = index;
            while (target > 0 && GetRank(Groups[target - 1]) > GetRank(Groups[index]))
            {
                target--;
            }

            if (target != index)
            {
                Groups.Move(index, target);
            }
        }
    }

    /// <summary>Gets the place of a group: tasks without a project, then the user's projects, then projects that are not on the list.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The place.</returns>
    private int GetRank(TaskGroupViewModel group)
    {
        for (var index = 0; index < projects.Items.Count; index++)
        {
            if (projects.Items[index].Info.Id == group.ProjectId)
            {
                return index;
            }
        }

        return projects.Items.Count;
    }
}
