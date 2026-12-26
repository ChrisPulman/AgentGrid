// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Computes when scheduled tasks run. A daily task keeps its time of day when the clocks change.</summary>
internal static class SchedulePlan
{
    /// <summary>The days in a week.</summary>
    private const int Week = 7;

    /// <summary>Finds the next time after a moment.</summary>
    /// <param name="task">The task.</param>
    /// <param name="after">The moment.</param>
    /// <param name="zone">Where the user is.</param>
    /// <returns>The time, or <see langword="null"/> when the task does not run again.</returns>
    internal static DateTimeOffset? FindNext(ScheduledTask task, DateTimeOffset after, TimeZoneInfo zone)
    {
        var first = ToInstant(task.Start, zone);
        return task.Repeat switch
        {
            _ when first > after && (task.Repeat != ScheduleRepeat.Weekdays || IsWeekday(task.Start)) => first,
            ScheduleRepeat.Once => null,
            ScheduleRepeat.Hourly => first + TimeSpan.FromHours(Math.Floor((after - first).TotalHours) + 1),
            _ => FindDay(task, after, zone),
        };
    }

    /// <summary>Finds the next day on which a task runs.</summary>
    /// <param name="task">The task.</param>
    /// <param name="after">The moment.</param>
    /// <param name="zone">Where the user is.</param>
    /// <returns>The time.</returns>
    private static DateTimeOffset FindDay(ScheduledTask task, DateTimeOffset after, TimeZoneInfo zone)
    {
        var step = task.Repeat == ScheduleRepeat.Weekly ? Week : 1;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        var passed = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(task.Start).DayNumber);
        var day = task.Start.AddDays(passed / step * step);
        while (ToInstant(day, zone) <= after || (task.Repeat == ScheduleRepeat.Weekdays && !IsWeekday(day)))
        {
            day = day.AddDays(step);
        }

        return ToInstant(day, zone);
    }

    /// <summary>Checks whether a day is one from Monday to Friday.</summary>
    /// <param name="day">The day.</param>
    /// <returns>Whether it is.</returns>
    private static bool IsWeekday(DateTime day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    /// <summary>Converts a time of the user's clock. One that the clock skips in spring is an hour later.</summary>
    /// <param name="time">The time.</param>
    /// <param name="zone">Where the user is.</param>
    /// <returns>The moment.</returns>
    private static DateTimeOffset ToInstant(DateTime time, TimeZoneInfo zone)
    {
        var plain = DateTime.SpecifyKind(time, DateTimeKind.Unspecified);
        plain = zone.IsInvalidTime(plain) ? plain.AddHours(1) : plain;
        return new(plain, zone.GetUtcOffset(plain));
    }
}
