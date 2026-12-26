// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests when scheduled tasks run.</summary>
internal sealed class ScheduleTests
{
    /// <summary>A place whose clocks change on 29 March and 25 October 2026.</summary>
    private static readonly TimeZoneInfo _zone = TimeZoneInfo.FromSerializedString(
        "Test;0;Test;Test;Test;[01:01:0001;12:31:9999;60;[0;01:00:00;3;5;0;];[0;02:00:00;10;5;0;];];");

    /// <summary>Each kind of task finds its next time, also over a weekend and a change of the clocks.</summary>
    /// <param name="repeat">How often the task runs.</param>
    /// <param name="start">Its first time.</param>
    /// <param name="after">The moment to look from.</param>
    /// <param name="expected">The next time, or an empty string.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ScheduleRepeat.Once, "2026-01-05T09:00", "2026-01-05T08:59Z", "2026-01-05T09:00Z")]
    [Arguments(ScheduleRepeat.Once, "2026-01-05T09:00", "2026-01-05T09:00Z", "")]
    [Arguments(ScheduleRepeat.Hourly, "2026-01-05T09:10", "2026-01-05T12:10Z", "2026-01-05T13:10Z")]
    [Arguments(ScheduleRepeat.Daily, "2026-01-05T09:00", "2026-01-09T08:00Z", "2026-01-09T09:00Z")]
    [Arguments(ScheduleRepeat.Daily, "2026-01-05T09:00", "2026-01-09T09:00Z", "2026-01-10T09:00Z")]
    [Arguments(ScheduleRepeat.Daily, "2026-03-20T09:00", "2026-03-28T10:00Z", "2026-03-29T08:00Z")]
    [Arguments(ScheduleRepeat.Daily, "2026-03-20T01:30", "2026-03-28T10:00Z", "2026-03-29T01:30Z")]
    [Arguments(ScheduleRepeat.Weekdays, "2026-01-05T09:00", "2026-01-09T10:00Z", "2026-01-12T09:00Z")]
    [Arguments(ScheduleRepeat.Weekdays, "2026-01-10T09:00", "2026-01-05T10:00Z", "2026-01-12T09:00Z")]
    [Arguments(ScheduleRepeat.Weekly, "2026-01-05T09:00", "2026-01-14T10:00Z", "2026-01-19T09:00Z")]
    internal async Task NextTimeIsFound(ScheduleRepeat repeat, string start, string after, string expected)
    {
        var task = new ScheduledTask(Guid.NewGuid(), "Test", repeat, DateTime.Parse(start, CultureInfo.InvariantCulture));
        var next = SchedulePlan.FindNext(task, DateTimeOffset.Parse(after, CultureInfo.InvariantCulture), _zone);
        await Assert.That(next?.UtcDateTime.ToString("yyyy-MM-dd'T'HH':'mm'Z'", CultureInfo.InvariantCulture) ?? string.Empty).IsEqualTo(expected);
    }
}
