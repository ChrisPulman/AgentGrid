// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;

namespace AgentGrid.Core.Contracts;

/// <summary>A weekly local-time window. Day bits identify the day on which the window starts.</summary>
/// <param name="Days">Selected weekdays, with Sunday in bit zero.</param>
/// <param name="FromMinute">Inclusive start minute of the day.</param>
/// <param name="ToMinute">Exclusive end minute; equal endpoints mean a full day.</param>
/// <param name="TimeZoneId">The IANA or Windows time zone identifier.</param>
internal sealed record NodeAvailability(int Days, int FromMinute, int ToMinute, string TimeZoneId)
{
    /// <summary>Minutes per hour.</summary>
    private const int MinutesPerHour = 60;

    /// <summary>Minutes per local day.</summary>
    private const int MinutesPerDay = 1440;

    /// <summary>All selected weekday bits.</summary>
    private const int AllDays = 127;

    /// <summary>Days searched for the next opening.</summary>
    private const int SearchDays = 8;

    /// <summary>Gets the Master's zone rules for hosts that use a different zone database.</summary>
    public string ZoneRules { get; init; } = string.Empty;

    /// <summary>Gets the conservative deadline of the current window, or null when closed or malformed.</summary>
    /// <param name="now">The current instant.</param>
    /// <returns>The exclusive UTC deadline, or <see cref="DateTimeOffset.MaxValue"/> for continuous coverage.</returns>
    internal DateTimeOffset? AvailableUntil(DateTimeOffset now)
    {
        var windows = Windows(now, FromMinute == ToMinute);
        foreach (var window in windows)
        {
            if (window.Start <= now && now < window.End)
            {
                return window.End;
            }
        }

        return null;
    }

    /// <summary>Reserves the estimated work plus one minute for handoff before a finite window closes.</summary>
    /// <param name="now">The scheduling instant.</param>
    /// <param name="workMinutes">Estimated work duration, or zero for a leader turn.</param>
    /// <returns>No deadline for continuous coverage, or a past deadline if the action cannot start.</returns>
    internal DateTimeOffset? StartBy(DateTimeOffset now, int workMinutes)
    {
        var end = AvailableUntil(now);
        if (end == DateTimeOffset.MaxValue)
        {
            return null;
        }

        var required = workMinutes + 1D;
        return end is { } until && (until - now).TotalMinutes >= required
            ? until.AddMinutes(-required)
            : DateTimeOffset.MinValue;
    }

    /// <summary>Describes the window and its current or next opening.</summary>
    /// <param name="now">The current instant.</param>
    /// <returns>A compact status suitable for a node card.</returns>
    internal string Describe(DateTimeOffset now)
    {
        var deadline = AvailableUntil(now);
        if (deadline == DateTimeOffset.MaxValue)
        {
            return "Available all day, every day";
        }

        string[] names = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
        List<string> selected = [];
        for (var index = 0; index < names.Length; index++)
        {
            if ((Days & (1 << index)) != 0)
            {
                selected.Add(names[index]);
            }
        }

        var days = string.Join(",", selected);
        var range = string.Create(CultureInfo.InvariantCulture, $"{FromMinute / MinutesPerHour:00}:{FromMinute % MinutesPerHour:00}–{ToMinute / MinutesPerHour:00}:{ToMinute % MinutesPerHour:00}");
        var prefix = $"{days} {range} {TimeZoneId}";
        if (deadline is { } until)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{prefix} · {Math.Floor((until - now).TotalMinutes):0} min left · until {until:yyyy-MM-dd HH:mm} UTC");
        }

        foreach (var window in Windows(now, true))
        {
            if (window.Start > now)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{prefix} · closed · next {window.Start:yyyy-MM-dd HH:mm} UTC");
            }
        }

        return $"{prefix} · closed";
    }

    /// <summary>Resolves repeated times toward the inside of the window and rejects skipped times.</summary>
    /// <param name="local">The local boundary.</param>
    /// <param name="zone">The selected zone.</param>
    /// <param name="opening">Whether this is the opening boundary.</param>
    /// <returns>The UTC boundary, or null for a skipped local time.</returns>
    private static DateTimeOffset? Resolve(DateTime local, TimeZoneInfo zone, bool opening)
    {
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        var offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            var smaller = offsets[0] < offsets[1] ? offsets[0] : offsets[1];
            var larger = offsets[0] > offsets[1] ? offsets[0] : offsets[1];
            offset = opening ? smaller : larger;
        }

        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>Merges adjoining windows.</summary>
    /// <param name="result">The accumulated windows.</param>
    /// <param name="first">The opening instant.</param>
    /// <param name="last">The closing instant.</param>
    private static void AppendWindow(List<(DateTimeOffset Start, DateTimeOffset End)> result, DateTimeOffset first, DateTimeOffset last)
    {
        if (result.Count > 0 && result[^1].End >= first)
        {
            var previous = result[^1];
            result[^1] = (previous.Start, last > previous.End ? last : previous.End);
        }
        else
        {
            result.Add((first, last));
        }
    }

    /// <summary>Checks the persisted window fields.</summary>
    /// <returns>Whether the values form a valid schedule.</returns>
    private bool IsValid() => Days > 0 && (Days & ~AllDays) == 0 && FromMinute is >= 0 and < MinutesPerDay && ToMinute is >= 0 and < MinutesPerDay && !string.IsNullOrWhiteSpace(TimeZoneId);

    /// <summary>Enumerates nearby valid windows in chronological order, failing closed for invalid input.</summary>
    /// <param name="now">The reference instant.</param>
    /// <param name="includeFuture">Whether to search the following week.</param>
    /// <returns>The conservative intervals.</returns>
    private List<(DateTimeOffset Start, DateTimeOffset End)> Windows(DateTimeOffset now, bool includeFuture)
    {
        List<(DateTimeOffset Start, DateTimeOffset End)> result = [];
        if (!IsValid())
        {
            return result;
        }

        try
        {
            var zone = ReadZone();
            if (Days == AllDays && FromMinute == ToMinute)
            {
                // Continuous coverage has no closing boundary, including during a clock change.
                return [(DateTimeOffset.MinValue, DateTimeOffset.MaxValue)];
            }

            var today = TimeZoneInfo.ConvertTime(now, zone).Date;
            for (var offset = -1; offset <= (includeFuture ? SearchDays : 0); offset++)
            {
                AddWindow(result, today, offset, zone);
            }
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException or System.Runtime.Serialization.SerializationException)
        {
            return [];
        }

        return result;
    }

    /// <summary>Uses native rules where possible and falls back to the transmitted rules across operating systems.</summary>
    /// <returns>The schedule zone.</returns>
    /// <exception cref="InvalidTimeZoneException">The supplied rules do not match the requested zone.</exception>
    private TimeZoneInfo ReadZone()
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out var zone))
        {
            return zone;
        }

        var supplied = TimeZoneInfo.FromSerializedString(ZoneRules);
        return supplied.Id == TimeZoneId ? supplied : throw new InvalidTimeZoneException("The supplied rules belong to a different time zone.");
    }

    /// <summary>Adds one valid local window.</summary>
    /// <param name="result">The accumulated windows.</param>
    /// <param name="today">The reference date.</param>
    /// <param name="offset">The day offset.</param>
    /// <param name="zone">The schedule zone.</param>
    private void AddWindow(List<(DateTimeOffset Start, DateTimeOffset End)> result, DateTime today, int offset, TimeZoneInfo zone)
    {
        var ticks = today.Ticks + ((long)offset * TimeSpan.TicksPerDay);
        if (ticks < 0 || ticks > DateTime.MaxValue.Ticks)
        {
            return;
        }

        var date = today.AddDays(offset);
        if ((Days & (1 << (int)date.DayOfWeek)) == 0)
        {
            return;
        }

        var start = date.AddMinutes(FromMinute);
        var end = date.AddMinutes(ToMinute);
        if (ToMinute <= FromMinute)
        {
            end = end.AddDays(1);
        }

        if (Resolve(start, zone, true) is { } first && Resolve(end, zone, false) is { } last && first < last)
        {
            AppendWindow(result, first, last);
        }
    }
}
