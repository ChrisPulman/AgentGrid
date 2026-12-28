// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services.Automation;

/// <summary>Calculates occurrences of a five-field numeric cron schedule.</summary>
internal static class AutomationCron
{
    /// <summary>The number of fields in an expression.</summary>
    private const int FieldCount = 5;

    /// <summary>The number of minutes in an hour.</summary>
    private const int MinuteCount = 60;

    /// <summary>The number of hours in a day.</summary>
    private const int HourCount = 24;

    /// <summary>The alternative numeric representation of Sunday.</summary>
    private const int SundayAlias = 7;

    /// <summary>The largest day of the month.</summary>
    private const int MaximumDay = 31;

    /// <summary>The number of months in a year.</summary>
    private const int MonthCount = 12;

    /// <summary>The length of the Gregorian calendar cycle.</summary>
    private const int GregorianCycleYears = 400;

    /// <summary>The largest accepted expression.</summary>
    private const int MaximumExpressionLength = 1024;

    /// <summary>The error for invalid or exhausted schedules.</summary>
    private const string InvalidSchedule = "The cron schedule has no valid next occurrence.";

    /// <summary>Finds the first occurrence strictly after an instant.</summary>
    /// <param name="expression">Five numeric cron fields.</param>
    /// <param name="zone">An explicit system time zone identifier.</param>
    /// <param name="after">The exclusive lower bound.</param>
    /// <returns>The next occurrence in UTC.</returns>
    /// <exception cref="InvalidOperationException">The schedule or zone is invalid, or no occurrence can be represented.</exception>
    internal static DateTimeOffset Next(string expression, string zone, DateTimeOffset after)
    {
        if (!IsValidInput(expression, zone))
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        var parts = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != FieldCount)
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        bool[][] fields = [Parse(parts[0], 0, MinuteCount - 1), Parse(parts[1], 0, HourCount - 1), Parse(parts[2], 1, MaximumDay), Parse(parts[3], 1, MonthCount), Parse(parts[4], 0, SundayAlias)];
        var timeZone = FindZone(zone);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, timeZone).DateTime);
        var endYear = Math.Min(DateOnly.MaxValue.Year, date.Year + GregorianCycleYears);
        while (date.Year <= endYear)
        {
            if (MatchesDate(date, fields, parts) && FindTime(date, fields, timeZone, after) is { } instant)
            {
                return instant;
            }

            if (IsLastDate(date, endYear))
            {
                break;
            }

            date = date.AddDays(1);
        }

        throw new InvalidOperationException(InvalidSchedule);
    }

    /// <summary>Checks the supplied expression and zone identifiers.</summary>
    /// <param name="expression">The schedule expression.</param>
    /// <param name="zone">The zone identifier.</param>
    /// <returns>Whether both inputs are usable.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsValidInput(string expression, string zone) =>
        !string.IsNullOrWhiteSpace(expression) && expression.Length <= MaximumExpressionLength && !string.IsNullOrWhiteSpace(zone);

    /// <summary>Checks whether the date is the end of the bounded search.</summary>
    /// <param name="date">The current date.</param>
    /// <param name="endYear">The last search year.</param>
    /// <returns>Whether no further date should be searched.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLastDate(DateOnly date, int endYear) =>
        date == DateOnly.MaxValue || (date.Year == endYear && date.Month == MonthCount && date.Day == MaximumDay);

    /// <summary>Finds the requested system zone.</summary>
    /// <param name="zone">The zone identifier.</param>
    /// <returns>The system zone.</returns>
    /// <exception cref="InvalidOperationException">The zone cannot be loaded.</exception>
    private static TimeZoneInfo FindZone(string zone)
    {
        TimeZoneInfo timeZone;
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(zone);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new InvalidOperationException(InvalidSchedule, exception);
        }

        return timeZone;
    }

    /// <summary>Checks whether the date satisfies the calendar fields.</summary>
    /// <param name="date">The local date.</param>
    /// <param name="fields">The parsed fields.</param>
    /// <param name="parts">The original fields.</param>
    /// <returns>Whether the date matches.</returns>
    private static bool MatchesDate(DateOnly date, bool[][] fields, string[] parts)
    {
        var dayMatches = fields[2][date.Day];
        var weekday = (int)date.DayOfWeek;
        var weekdayMatches = fields[4][weekday] || (weekday == 0 && fields[4][SundayAlias]);
        var matchesDate = parts[2][0] == '*' || parts[4][0] == '*' ? dayMatches && weekdayMatches : dayMatches || weekdayMatches;
        return fields[3][date.Month] && matchesDate;
    }

    /// <summary>Finds the first matching time on a local date.</summary>
    /// <param name="date">The local date.</param>
    /// <param name="fields">The parsed fields.</param>
    /// <param name="zone">The schedule zone.</param>
    /// <param name="after">The exclusive lower bound.</param>
    /// <returns>The occurrence, or null.</returns>
    private static DateTimeOffset? FindTime(DateOnly date, bool[][] fields, TimeZoneInfo zone, DateTimeOffset after)
    {
        for (var hour = 0; hour < HourCount; hour++)
        {
            if (!fields[1][hour])
            {
                continue;
            }

            for (var minute = 0; minute < MinuteCount; minute++)
            {
                if (fields[0][minute] && ResolveTime(date.ToDateTime(new(hour, minute)), zone, after) is { } instant)
                {
                    return instant;
                }
            }
        }

        return null;
    }

    /// <summary>Resolves a local time, choosing the first instant in a repeated interval.</summary>
    /// <param name="local">The local time.</param>
    /// <param name="zone">The schedule zone.</param>
    /// <param name="after">The exclusive lower bound.</param>
    /// <returns>The occurrence, or null.</returns>
    private static DateTimeOffset? ResolveTime(DateTime local, TimeZoneInfo zone, DateTimeOffset after)
    {
        if (zone.IsInvalidTime(local))
        {
            return null;
        }

        var offset = zone.GetUtcOffset(local);
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);
            offset = offsets[0] > offsets[1] ? offsets[0] : offsets[1];
        }

        try
        {
            var instant = new DateTimeOffset(local, offset).ToUniversalTime();
            return instant > after ? instant : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Parses a numeric field into its accepted values.</summary>
    /// <param name="field">The field text.</param>
    /// <param name="minimum">The smallest value.</param>
    /// <param name="maximum">The largest value.</param>
    /// <returns>A lookup indexed by value.</returns>
    /// <exception cref="InvalidOperationException">The field is invalid.</exception>
    private static bool[] Parse(string field, int minimum, int maximum)
    {
        var values = new bool[maximum + 1];
        foreach (var item in field.Split(','))
        {
            AddItem(values, item, minimum, maximum);
        }

        return values;
    }

    /// <summary>Adds a list item to a field lookup.</summary>
    /// <param name="values">The field lookup.</param>
    /// <param name="item">The list item.</param>
    /// <param name="minimum">The smallest value.</param>
    /// <param name="maximum">The largest value.</param>
    /// <exception cref="InvalidOperationException">The item is invalid.</exception>
    private static void AddItem(bool[] values, string item, int minimum, int maximum)
    {
        var stepParts = item.Split('/');
        if (stepParts.Length > 2 || stepParts[0].Length == 0)
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        var step = 1;
        if (stepParts.Length == 2 && (!int.TryParse(stepParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out step) || step <= 0))
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        var (first, last) = ParseRange(stepParts[0], minimum, maximum, stepParts.Length == 2);
        for (var value = first; value <= last;)
        {
            values[value] = true;
            if (step > last - value)
            {
                break;
            }

            value += step;
        }
    }

    /// <summary>Parses a range within a field.</summary>
    /// <param name="text">The range text.</param>
    /// <param name="minimum">The smallest value.</param>
    /// <param name="maximum">The largest value.</param>
    /// <param name="hasStep">Whether a step was supplied.</param>
    /// <returns>The inclusive endpoints.</returns>
    /// <exception cref="InvalidOperationException">The range is invalid.</exception>
    private static (int First, int Last) ParseRange(string text, int minimum, int maximum, bool hasStep)
    {
        if (text == "*")
        {
            return (minimum, maximum);
        }

        var range = text.Split('-');
        if (range.Length > 2 || !int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first))
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        var last = hasStep ? maximum : first;
        if (range.Length == 2 && !int.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out last))
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        if (first < minimum || last > maximum || first > last)
        {
            throw new InvalidOperationException(InvalidSchedule);
        }

        return (first, last);
    }
}
