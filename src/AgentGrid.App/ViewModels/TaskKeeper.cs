// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Names, deletes and removes tasks and projects for the master.</summary>
/// <param name="main">The master.</param>
internal sealed class TaskKeeper(MainViewModel main) : ITaskOwner
{
    /// <summary>The name of a task.</summary>
    private const string Task = "task";

    /// <summary>The name of a scheduled task.</summary>
    private const string ScheduledTask = "scheduled task";

    /// <summary>Gets the isolated turn recovery workflow.</summary>
    internal CheckpointReview Checkpoints { get; } = new(main);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Open(ThreadViewModel thread) => main.Open(thread);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SaveTitle(ThreadViewModel thread) => main.Change(settings => TaskRecords.SetTitle(settings, thread.TaskIds, thread.Name));

    /// <inheritdoc/>
    public string DescribeDuty(ThreadViewModel thread)
    {
        if (thread.IsActive)
        {
            return "It is still working. Stop it first.";
        }

        return main.Schedule.FindOrder(thread) is { } order ? $"It belongs to the scheduled task \"{order.Title}\". Remove that first." : string.Empty;
    }

    /// <inheritdoc/>
    public void Delete(ThreadViewModel thread)
    {
        var reason = DescribeDuty(thread);
        if (reason.Length > 0)
        {
            main.Confirm.Tell("This task cannot be deleted now", reason);
            return;
        }

        var waiting = thread.Queue.HasItems ? " What waits in its queue is deleted as well." : string.Empty;
        main.Confirm.Ask(
            $"Delete \"{thread.Title}\"?",
            $"The conversation is deleted here and on the computer that led it.{waiting} Files that the task has changed stay. This cannot be undone.",
            "Delete",
            () => DeleteNow(thread));
    }

    /// <inheritdoc/>
    public void Remove(ProjectInfo project)
    {
        if (CountActive(project) is > 0 and var active)
        {
            var (verb, tasks) = active == 1 ? ("is", "it") : ("are", "them");
            main.Confirm.Tell($"{project.Name} cannot be removed now", $"{Count(active, Task)} of this project {verb} still working. Stop {tasks} or wait for the end.");
            return;
        }

        if (main.HasWorkspaceEdits(project.Id))
        {
            main.Confirm.Tell($"{project.Name} has unsaved changes", "Save or revert the workspace edits before removing this project.");
            return;
        }

        var number = main.Tasks.ListTasks(project.Id).Length;
        var scheduled = main.Schedule.ListOf(project.Id).Count;
        var parts = (number, scheduled) switch
        {
            (0, 0) => "It has no tasks.",
            (_, 0) => $"Its {Count(number, Task)} will be deleted.",
            (0, _) => $"Its {Count(scheduled, ScheduledTask)} will be removed as well and will not run any more.",
            _ => $"Its {Count(number, Task)} will be deleted, and its {Count(scheduled, ScheduledTask)} will be removed as well and will not run any more.",
        };
        main.Confirm.Ask(
            $"Remove {project.Name}?",
            $"{parts} Workspace tabs and their running terminals will close. The files of the project stay on every computer. This cannot be undone.",
            "Remove",
            () => RemoveNow(project));
    }

    /// <summary>Writes a number of things.</summary>
    /// <param name="number">The number.</param>
    /// <param name="name">One of the things.</param>
    /// <returns>The words.</returns>
    private static string Count(int number, string name) => $"{number} {name}{(number == 1 ? string.Empty : "s")}";

    /// <summary>Deletes a conversation, unless it has begun to work since the question.</summary>
    /// <param name="thread">The conversation.</param>
    private void DeleteNow(ThreadViewModel thread)
    {
        if (DescribeDuty(thread).Length == 0)
        {
            Forget([thread]);
        }
    }

    /// <summary>Counts the tasks of a project that work now.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The number.</returns>
    private int CountActive(ProjectInfo project)
    {
        var count = 0;
        foreach (var thread in main.Tasks.ListTasks(project.Id))
        {
            count += thread.IsActive ? 1 : 0;
        }

        return count;
    }

    /// <summary>Removes a project with its tasks and scheduled tasks, unless one of them has started since the question.</summary>
    /// <param name="project">The project.</param>
    private void RemoveNow(ProjectInfo project)
    {
        if (CountActive(project) > 0 || main.HasWorkspaceEdits(project.Id))
        {
            Remove(project);
            return;
        }

        main.Schedule.RemoveOf(project.Id);
        Forget(main.Tasks.ListTasks(project.Id));
        main.Projects.Remove(project);
    }

    /// <summary>Deletes conversations.</summary>
    /// <param name="threads">The conversations.</param>
    private void Forget(ThreadViewModel[] threads)
    {
        foreach (var thread in threads)
        {
            main.Change(settings => TaskRecords.Delete(settings, thread.TaskIds));
            main.Forget(thread);
        }

        main.SaveQueues();
    }
}
