// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Starts tasks at set times while the program is open. A task whose time has passed meanwhile starts once when the program opens.</summary>
internal sealed class ScheduleViewModel : ViewModel
{
    /// <summary>How often to look for tasks that are due.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(15);

    /// <summary>Starts tasks and keeps them.</summary>
    private readonly IScheduleOwner _owner;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The task that is being changed, or <see langword="null"/> for a new one.</summary>
    private ScheduledTaskViewModel? _edited;

    /// <summary>Initializes a new instance of the <see cref="ScheduleViewModel"/> class.</summary>
    /// <param name="owner">Starts tasks and keeps them.</param>
    /// <param name="projects">The projects.</param>
    /// <param name="tasks">The tasks.</param>
    /// <param name="timeProvider">The clock.</param>
    public ScheduleViewModel(IScheduleOwner owner, ProjectListViewModel projects, ScheduledTask[] tasks, TimeProvider timeProvider)
    {
        _owner = owner;
        _timeProvider = timeProvider;
        Projects = projects;
        foreach (var task in tasks)
        {
            Items.Add(Create(task));
        }
    }

    /// <summary>Gets how often a task can run.</summary>
    public static string[] Repeats { get; } = ["Once", "Every hour", "Every day", "Monday to Friday", "Every week"];

    /// <summary>Gets the limits for the task being written.</summary>
    public TaskBudgetViewModel Budget { get; } = new();

    /// <summary>Gets the projects.</summary>
    public ProjectListViewModel Projects { get; }

    /// <summary>Gets the tasks.</summary>
    public ObservableCollection<ScheduledTaskViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether there is no task.</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Gets a value indicating whether a task is being written.</summary>
    public bool IsEditing { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets what the task does.</summary>
    public string Prompt { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets how often it runs, as a position in <see cref="Repeats"/>.</summary>
    public int Repeat { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the first day.</summary>
    public DateTime? Day { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the time of day.</summary>
    public TimeSpan? Time { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the project.</summary>
    public ProjectViewModel? Project { get; set => Set(ref field, value); }

    /// <summary>Gets or sets a value indicating whether the grid goes on until the goal is reached.</summary>
    public bool IsGoal { get; set => Set(ref field, value); }

    /// <summary>Gets what is wrong with the task that is being written.</summary>
    public string Problem { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Starts a new task.</summary>
    internal void Add()
    {
        var soon = _timeProvider.GetLocalNow().DateTime.AddHours(1);
        Edit(null, new(Guid.Empty, string.Empty, ScheduleRepeat.Daily, DateOnly.FromDateTime(soon).ToDateTime(new(soon.Hour, 0))) { ProjectId = Projects.Selected.Info.Id });
    }

    /// <summary>Changes a task.</summary>
    /// <param name="item">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Change(ScheduledTaskViewModel item) => Edit(item, item.Task);

    /// <summary>Drops what is being written.</summary>
    internal void Cancel() => IsEditing = false;

    /// <summary>Keeps the task that is being written.</summary>
    internal void Save()
    {
        if (Project is null || !Projects.Items.Contains(Project))
        {
            Problem = "The original project is unavailable. Select another project or choose No project.";
            return;
        }

        ScheduledTask task;
        try
        {
            task = Read();
        }
        catch (InvalidOperationException exception)
        {
            Problem = exception.Message;
            return;
        }

        Problem = task switch
        {
            { Prompt.Length: 0 } => "Say what the grid should do.",
            { Next: null } => "This time has passed. Choose a later one.",
            _ => string.Empty,
        };
        if (Problem.Length > 0)
        {
            return;
        }

        var place = _edited is null ? -1 : Items.IndexOf(_edited);
        if (place < 0)
        {
            Items.Add(Create(task));
        }
        else
        {
            Items[place] = Create(task);
        }

        IsEditing = false;
        Keep();
    }

    /// <summary>Removes a task.</summary>
    /// <param name="item">The task.</param>
    internal void Remove(ScheduledTaskViewModel item)
    {
        _ = Items.Remove(item);
        IsEditing = IsEditing && _edited != item;
        Keep();
    }

    /// <summary>Lists the tasks of a project.</summary>
    /// <param name="projectId">The project.</param>
    /// <returns>The tasks.</returns>
    internal List<ScheduledTaskViewModel> ListOf(Guid projectId)
    {
        var items = new List<ScheduledTaskViewModel>();
        foreach (var item in Items)
        {
            if (item.Task.ProjectId == projectId)
            {
                items.Add(item);
            }
        }

        return items;
    }

    /// <summary>Removes the tasks of a project.</summary>
    /// <param name="projectId">The project.</param>
    internal void RemoveOf(Guid projectId)
    {
        foreach (var item in ListOf(projectId))
        {
            Remove(item);
        }
    }

    /// <summary>Finds the scheduled task that a conversation carries out.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The task, or <see langword="null"/>.</returns>
    internal ScheduledTaskViewModel? FindOrder(ThreadViewModel thread)
    {
        foreach (var item in Items)
        {
            if (thread.CarriesOut(item.Task.Id))
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>Starts a task now. Its times stay.</summary>
    /// <param name="item">The task.</param>
    internal void RunNow(ScheduledTaskViewModel item)
    {
        item.Problem = _owner.Run(item.Task);
        if (item.Problem.Length > 0)
        {
            return;
        }

        item.Show(item.Task with { Last = _timeProvider.GetUtcNow() });
        Keep();
    }

    /// <summary>Starts the tasks that are due. One that cannot start yet is tried again.</summary>
    internal void Check()
    {
        var now = _timeProvider.GetUtcNow();
        var isChanged = false;
        foreach (var item in Items)
        {
            if (!item.Task.IsEnabled || item.Task.Next is not { } next || next > now)
            {
                continue;
            }

            if (_owner.FindDuty(item.Task) is { Link.LacksAgenda: false } host)
            {
                // The host starts it by itself, whether this program runs or not.
                item.Problem = host.IsOnline ? item.Problem : $"Waits until {host.Name} can be reached.";
                continue;
            }

            item.Problem = _owner.Run(item.Task);
            if (item.Problem.Length > 0)
            {
                continue;
            }

            item.Show(item.Task with { Last = now, Next = SchedulePlan.FindNext(item.Task, now, _timeProvider.LocalTimeZone) });
            isChanged = true;
        }

        ShowDuties();
        if (isChanged)
        {
            Keep();
        }
    }

    /// <summary>Takes over what a host tells about the tasks it starts.</summary>
    /// <param name="host">The host.</param>
    /// <param name="tasks">The tasks as it knows them.</param>
    internal void Learn(HostViewModel host, ScheduledTask[] tasks)
    {
        var isChanged = false;
        foreach (var item in Items)
        {
            if (Array.Find(tasks, task => task.Id == item.Task.Id) is not { } known)
            {
                continue;
            }

            var joined = item.Task.Join(known);
            item.Problem = _owner.FindDuty(item.Task) == host ? joined.Problem : item.Problem;
            joined = joined with { Problem = string.Empty };
            isChanged |= joined != item.Task;
            item.Show(joined);
        }

        if (isChanged)
        {
            _owner.SaveSchedule(ListTasks(), isChanged: false);
        }
    }

    /// <summary>Shows which computer starts each task.</summary>
    internal void ShowDuties()
    {
        foreach (var item in Items)
        {
            item.Duty = _owner.FindDuty(item.Task) switch
            {
                null => "Waits for an orchestrator that has its project",
                { Link.LacksAgenda: true } host => $"Starts only while this program is open, because {host.Name} has an older AgentGrid",
                { IsOnline: false } host => $"{host.Name} starts it, but cannot be reached now",
                var host => $"{host.Name} starts it",
            };
        }
    }

    /// <summary>Looks for tasks that are due until the program ends.</summary>
    /// <param name="cancellationToken">Ends with the program.</param>
    /// <returns>A task that ends then.</returns>
    internal async Task WatchAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                Check();
            }
        }
        catch (OperationCanceledException)
        {
            // The program ends.
        }
    }

    /// <summary>Reads the form.</summary>
    /// <returns>The task.</returns>
    private ScheduledTask Read()
    {
        var day = DateOnly.FromDateTime(Day ?? _timeProvider.GetLocalNow().DateTime);
        var known = _edited?.Task;
        var task = new ScheduledTask(known?.Id ?? Guid.NewGuid(), Prompt.Trim(), (ScheduleRepeat)Repeat, day.ToDateTime(TimeOnly.FromTimeSpan(Time ?? TimeSpan.Zero)))
        {
            ProjectId = Project?.Info.Id ?? Guid.Empty,
            IsGoal = IsGoal,
            Budget = Budget.Read(),
            Last = known?.Last,
        };
        return task with { Next = SchedulePlan.FindNext(task, _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone) };
    }

    /// <summary>Shows a task in the form.</summary>
    /// <param name="item">The task that is changed, or <see langword="null"/>.</param>
    /// <param name="task">Its values.</param>
    private void Edit(ScheduledTaskViewModel? item, ScheduledTask task)
    {
        _edited = item;
        Budget.Show(task.Budget);
        (Prompt, Repeat, IsGoal, Problem) = (task.Prompt, (int)task.Repeat, task.IsGoal, string.Empty);
        Day = DateOnly.FromDateTime(task.Start).ToDateTime(default);
        Time = TimeOnly.FromDateTime(task.Start).ToTimeSpan();
        Project = FindProject(task.ProjectId);
        IsEditing = true;
    }

    /// <summary>Distinguishes an unavailable project from an intentional projectless schedule.</summary>
    /// <param name="id">The saved project identifier.</param>
    /// <returns>The matching choice, or null when the project is missing.</returns>
    private ProjectViewModel? FindProject(Guid id)
    {
        var project = Projects.Find(id);
        return project.Info.Id == id ? project : null;
    }

    /// <summary>Shows a task in the list.</summary>
    /// <param name="task">The task.</param>
    /// <returns>What the list shows.</returns>
    private ScheduledTaskViewModel Create(ScheduledTask task) =>
        new(task, FindProject(task.ProjectId)?.Name ?? "Project unavailable", Switch);

    /// <summary>Turns a task on or off. One that is turned on again does not make up for what it has missed.</summary>
    /// <param name="item">The task.</param>
    /// <param name="isEnabled">Whether it starts by itself.</param>
    private void Switch(ScheduledTaskViewModel item, bool isEnabled)
    {
        item.Problem = string.Empty;
        item.Show(item.Task with { IsEnabled = isEnabled, Next = SchedulePlan.FindNext(item.Task, _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone) });
        Keep();
    }

    /// <summary>Lists the tasks.</summary>
    /// <returns>The tasks.</returns>
    private ScheduledTask[] ListTasks()
    {
        var tasks = new ScheduledTask[Items.Count];
        for (var index = 0; index < tasks.Length; index++)
        {
            tasks[index] = Items[index].Task;
        }

        return tasks;
    }

    /// <summary>Remembers the tasks after a change.</summary>
    private void Keep()
    {
        Raise(nameof(IsEmpty));
        ShowDuties();
        _owner.SaveSchedule(ListTasks(), isChanged: true);
    }
}
