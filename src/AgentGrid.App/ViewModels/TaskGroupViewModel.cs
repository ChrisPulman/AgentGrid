// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.ComponentModel;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows the tasks of one project.</summary>
/// <param name="projectId">The project, or an empty identifier for tasks without one.</param>
/// <param name="open">Shows a task and opens its project.</param>
internal sealed class TaskGroupViewModel(Guid projectId, Action<ThreadViewModel> open) : ViewModel
{
    /// <summary>The task that is selected.</summary>
    private ThreadViewModel? _selected;

    /// <summary>Gets the project.</summary>
    public Guid ProjectId => projectId;

    /// <summary>Gets what is known about the project, or <see langword="null"/> for tasks without one.</summary>
    public ProjectInfo? Project { get; private set; }

    /// <summary>Gets the name of the project.</summary>
    public string Name
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Label));
            }
        }
    } = string.Empty;

    /// <summary>Gets where the project is, or <see langword="null"/> when there is nothing to say.</summary>
    public string? Detail { get; private set => Set(ref field, value); }

    /// <summary>Gets the tasks, newest first.</summary>
    public ObservableCollection<ThreadViewModel> Threads { get; } = [];

    /// <summary>Gets or sets the task that is selected. The list of another group clears it by selecting one of its own.</summary>
    public ThreadViewModel? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value) && value is not null)
            {
                open(value);
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether the tasks are shown.</summary>
    public bool IsExpanded
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(IsStateShown));
            }
        }
    } = true;

    /// <summary>Gets how many tasks there are and how many of them go on.</summary>
    public string Summary
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Label));
            }
        }
    } = string.Empty;

    /// <summary>Gets the name and the state, for a screen reader.</summary>
    public string Label => $"{Name}, {Summary}";

    /// <summary>Gets the color of what goes on in the group.</summary>
    public Tone Tone
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(IsStateShown));
            }
        }
    }

    /// <summary>Gets a value indicating whether the group itself shows its state, because its tasks are hidden.</summary>
    public bool IsStateShown => !IsExpanded && Tone != Tone.Idle;

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => Label;

    /// <summary>Shows what is known about the project.</summary>
    /// <param name="project">The project, or <see langword="null"/> for tasks without one.</param>
    internal void Show(ProjectInfo? project)
    {
        Project = project;
        Name = project?.Name ?? ProjectViewModel.NoneName;
        Detail = project switch
        {
            { Remote.Length: > 0 } => project.Remote,
            { Folders: [var folder, ..] } => folder.Path,
            _ => null,
        };
    }

    /// <summary>Selects a task without opening it.</summary>
    /// <param name="thread">The task that is shown, which can belong to another group.</param>
    internal void Select(ThreadViewModel? thread) => _ = Set(ref _selected, thread is not null && Threads.Contains(thread) ? thread : null, nameof(Selected));

    /// <summary>Adds a task.</summary>
    /// <param name="index">Its place.</param>
    /// <param name="thread">The task.</param>
    internal void Insert(int index, ThreadViewModel thread)
    {
        Threads.Insert(index, thread);
        thread.PropertyChanged += OnThreadChanged;
        ShowState();
    }

    /// <summary>Removes a task.</summary>
    /// <param name="thread">The task.</param>
    internal void Remove(ThreadViewModel thread)
    {
        thread.PropertyChanged -= OnThreadChanged;
        _ = Threads.Remove(thread);
        Select(_selected);
        ShowState();
    }

    /// <summary>Follows the state of a task.</summary>
    /// <param name="sender">The task.</param>
    /// <param name="args">What has changed.</param>
    private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ThreadViewModel.Tone) or nameof(ThreadViewModel.IsActive))
        {
            ShowState();
        }
    }

    /// <summary>Adds up the states of the tasks.</summary>
    private void ShowState()
    {
        var (active, asking) = (0, 0);
        foreach (var thread in Threads)
        {
            active += thread.IsActive ? 1 : 0;
            asking += thread.IsActive && thread.Tone == Tone.Warning ? 1 : 0;
        }

        (Summary, Tone) = (active, asking) switch
        {
            (_, > 0) => ("needs you", Tone.Warning),
            (> 0, _) => ($"{active} of {Threads.Count} working", Tone.Busy),
            _ => (Threads.Count == 1 ? "1 task" : $"{Threads.Count} tasks", Tone.Idle),
        };
    }
}
