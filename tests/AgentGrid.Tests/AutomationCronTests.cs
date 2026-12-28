// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Automation;

namespace AgentGrid.Tests;

/// <summary>Tests numeric cron schedules and time zone transitions.</summary>
internal sealed class AutomationCronTests
{
    /// <summary>The UTC time zone identifier.</summary>
    private const string Utc = "UTC";

    /// <summary>A schedule firing every minute.</summary>
    private const string EveryMinute = "* * * * *";

    /// <summary>A schedule for half past one in the morning.</summary>
    private const string HalfPastOne = "30 1 * * *";

    /// <summary>Schedules are exclusive of the supplied instant.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StrictlyAfterAndCalendarBoundary()
    {
        var after = new DateTimeOffset(2024, 12, 31, 23, 59, 0, TimeSpan.Zero);
        await Assert.That(AutomationCron.Next(EveryMinute, Utc, after)).IsEqualTo(new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next("0 0 29 2 *", Utc, after)).IsEqualTo(new(2028, 2, 29, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(static () => AutomationCron.Next(EveryMinute, Utc, DateTimeOffset.MaxValue)).Throws<InvalidOperationException>();
    }

    /// <summary>Numeric lists, ranges, steps and the day-of-month/day-of-week union are supported.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NumericFieldsAndDayUnion()
    {
        var after = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await Assert.That(AutomationCron.Next("5,10-20/5 1-3/2 * * *", Utc, after)).IsEqualTo(new(2025, 1, 1, 1, 5, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next("0 0 15 * 0", Utc, after)).IsEqualTo(new(2025, 1, 5, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next("0 0 * * 7", Utc, after)).IsEqualTo(new(2025, 1, 5, 0, 0, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next("0 0 */2 * *", Utc, after)).IsEqualTo(new(2025, 1, 3, 0, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Malformed, impossible and unknown-zone schedules fail explicitly.</summary>
    /// <param name="expression">The invalid schedule.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("* * * *")]
    [Arguments("60 * * * *")]
    [Arguments("*/0 * * * *")]
    [Arguments("5-2 * * * *")]
    [Arguments("1,,2 * * * *")]
    [Arguments("0 0 31 2 *")]
    internal async Task InvalidSchedulesFail(string expression)
    {
        await Assert.That(() => AutomationCron.Next(expression, Utc, DateTimeOffset.UnixEpoch)).Throws<InvalidOperationException>();
        await Assert.That(static () => AutomationCron.Next(EveryMinute, "No/Such_Zone", DateTimeOffset.UnixEpoch)).Throws<InvalidOperationException>();
    }

    /// <summary>Changing the explicit time zone changes the corresponding UTC instant.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsesTheSpecifiedZone()
    {
        var after = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await Assert.That(AutomationCron.Next("0 9 * * *", Utc, after)).IsEqualTo(new(2025, 1, 1, 9, 0, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next("0 9 * * *", EasternZone(), after)).IsEqualTo(new(2025, 1, 1, 14, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Nonexistent times are skipped and repeated wall times fire only once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DaylightSavingTransitions()
    {
        var zone = EasternZone();
        var spring = new DateTimeOffset(2025, 3, 9, 0, 0, 0, TimeSpan.Zero);
        await Assert.That(AutomationCron.Next("30 2 * * *", zone, spring)).IsEqualTo(new(2025, 3, 10, 6, 30, 0, TimeSpan.Zero));
        var fall = new DateTimeOffset(2025, 11, 2, 0, 0, 0, TimeSpan.Zero);
        var first = AutomationCron.Next(HalfPastOne, zone, fall);
        await Assert.That(first).IsEqualTo(new(2025, 11, 2, 5, 30, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next(HalfPastOne, zone, first)).IsEqualTo(new(2025, 11, 3, 6, 30, 0, TimeSpan.Zero));
        await Assert.That(AutomationCron.Next(HalfPastOne, zone, new(2025, 11, 2, 6, 0, 0, TimeSpan.Zero))).IsEqualTo(new(2025, 11, 3, 6, 30, 0, TimeSpan.Zero));
    }

    /// <summary>Gets the Eastern time zone identifier for this platform.</summary>
    /// <returns>The system zone identifier.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string EasternZone() => OperatingSystem.IsWindows() ? "Eastern Standard Time" : "America/New_York";
}
