// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a scheduled task.</summary>
/// <param name="task">The task.</param>
/// <param name="project">The name of its project.</param>
/// <param name="onSwitched">Handles that the user turned it on or off.</param>
internal sealed class ScheduledTaskViewModel(ScheduledTask task, string project, Action<ScheduledTaskViewModel, bool> onSwitched) : ViewModel
{
    /// <summary>The most characters of a title.</summary>
    private const int TitleLength = 100;

    /// <summary>Gets the task.</summary>
    public ScheduledTask Task { get; private set; } = task;

    /// <summary>Gets the first line of the prompt.</summary>
    public string Title
    {
        get
        {
            var line = Task.Prompt.Split('\n')[0].Trim();
            return line.Length > TitleLength ? $"{line[..TitleLength]}…" : line;
        }
    }

    /// <summary>Gets how often it runs, and for which project.</summary>
    public string Detail => $"{Describe(Task)}, {(project.Length > 0 ? project : ProjectViewModel.NoneName)}{(Task.IsGoal ? ", as a goal" : string.Empty)}";

    /// <summary>Gets when it runs next and when it ran last.</summary>
    public string Times
    {
        get
        {
            var next = Task switch
            {
                { IsEnabled: false } => "Turned off",
                { Next: { } time } => $"Next: {Format(time)}",
                _ => "Does not run again",
            };
            return Task.Last is { } last ? $"{next}. Last: {Format(last)}" : next;
        }
    }

    /// <summary>Gets which computer starts it.</summary>
    public string Duty { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets why it has not started yet, or an empty string.</summary>
    public string Problem { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets a value indicating whether it starts by itself.</summary>
    public bool IsEnabled
    {
        get => Task.IsEnabled;
        set
        {
            if (value != Task.IsEnabled)
            {
                onSwitched(this, value);
            }
        }
    }

    /// <summary>Describes it for a screen reader.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Title}, {Detail}, {Times}";

    /// <summary>Shows a changed task.</summary>
    /// <param name="changed">The task.</param>
    internal void Show(ScheduledTask changed)
    {
        Task = changed;
        Raise(nameof(Times));
        Raise(nameof(IsEnabled));
    }

    /// <summary>Says how often a task runs.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The words.</returns>
    private static string Describe(ScheduledTask task)
    {
        var time = task.Start.ToString("HH:mm", CultureInfo.InvariantCulture);
        return task.Repeat switch
        {
            ScheduleRepeat.Hourly => "Every hour",
            ScheduleRepeat.Daily => $"Every day at {time}",
            ScheduleRepeat.Weekdays => $"Monday to Friday at {time}",
            ScheduleRepeat.Weekly => $"Every {task.Start.DayOfWeek} at {time}",
            _ => "Once",
        };
    }

    /// <summary>Writes a time as the user's clock shows it.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Format(DateTimeOffset time) => time.ToLocalTime().ToString("ddd d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
}
