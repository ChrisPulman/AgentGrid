// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests weekly node windows, boundaries and clock transitions.</summary>
internal sealed class NodeAvailabilityTests
{
    /// <summary>Monday's weekday bit.</summary>
    private const int Monday = 2;

    /// <summary>Monday and Tuesday weekday bits.</summary>
    private const int MondayTuesday = 6;

    /// <summary>Nine in the morning in minutes.</summary>
    private const int NineAm = 540;

    /// <summary>Five in the afternoon in minutes.</summary>
    private const int FivePm = 1020;

    /// <summary>Ten at night in minutes.</summary>
    private const int TenPm = 1320;

    /// <summary>Two in the morning in minutes.</summary>
    private const int TwoAm = 120;

    /// <summary>Half past one in minutes.</summary>
    private const int HalfPastOne = 90;

    /// <summary>Three in the morning in minutes.</summary>
    private const int ThreeAm = 180;

    /// <summary>Hours in the workday.</summary>
    private const int WorkdayHours = 8;

    /// <summary>Hours from ten at night to one in the morning.</summary>
    private const int AfterMidnightHours = 3;

    /// <summary>Hours in the overnight window.</summary>
    private const int OvernightHours = 4;

    /// <summary>Hours from ten at night to nine the next morning.</summary>
    private const int UntilNextMorningHours = 11;

    /// <summary>Hours until the merged window closes.</summary>
    private const int UntilMergedClosingHours = 35;

    /// <summary>Summer hours remaining until closing.</summary>
    private const int SummerRemainingHours = 7;

    /// <summary>The IANA identifier for London.</summary>
    private const string LondonIana = "Europe/London";

    /// <summary>The Windows identifier for London.</summary>
    private const string LondonWindows = "GMT Standard Time";

    /// <summary>Gets the native identifier usable with invariant globalization.</summary>
    private static string LondonZone => OperatingSystem.IsWindows() ? LondonWindows : LondonIana;

    /// <summary>Windows include their start and exclude their deadline.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InclusiveOpeningAndExclusiveClosing()
    {
        var window = new NodeAvailability(Monday, NineAm, FivePm, "UTC");
        var start = new DateTimeOffset(2026, 12, 28, 9, 0, 0, TimeSpan.Zero);
        await Assert.That(window.AvailableUntil(start.AddTicks(-1))).IsNull();
        await Assert.That(window.AvailableUntil(start)).IsEqualTo(start.AddHours(WorkdayHours));
        await Assert.That(window.AvailableUntil(start.AddHours(WorkdayHours))).IsNull();
        await Assert.That(window.AvailableUntil(start.AddDays(1))).IsNull();
    }

    /// <summary>Overnight windows belong to the opening weekday.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OvernightAndFullDay()
    {
        var monday = new DateTimeOffset(2026, 12, 28, 22, 0, 0, TimeSpan.Zero);
        var overnight = new NodeAvailability(Monday, TenPm, TwoAm, "UTC");
        await Assert.That(overnight.AvailableUntil(monday.AddHours(AfterMidnightHours))).IsEqualTo(monday.AddHours(OvernightHours));
        await Assert.That(overnight.AvailableUntil(monday.AddHours(OvernightHours))).IsNull();
        var fullDay = new NodeAvailability(Monday, NineAm, NineAm, "UTC");
        await Assert.That(fullDay.AvailableUntil(monday)).IsEqualTo(monday.AddHours(UntilNextMorningHours));
        await Assert.That((fullDay with { Days = MondayTuesday }).AvailableUntil(monday)).IsEqualTo(monday.AddHours(UntilMergedClosingHours));
    }

    /// <summary>Invalid schedules cannot make a node available.</summary>
    /// <param name="days">The weekday mask.</param>
    /// <param name="from">The opening minute.</param>
    /// <param name="to">The closing minute.</param>
    /// <param name="zone">The zone identifier.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(0, 0, 60, "UTC")]
    [Arguments(128, 0, 60, "UTC")]
    [Arguments(-1, 0, 60, "UTC")]
    [Arguments(127, -1, 60, "UTC")]
    [Arguments(127, 0, 1440, "UTC")]
    [Arguments(127, 0, 60, "No/Such_Zone")]
    internal async Task MalformedFailsClosed(int days, int from, int to, string zone) =>
        await Assert.That(new NodeAvailability(days, from, to, zone).AvailableUntil(DateTimeOffset.UnixEpoch)).IsNull();

    /// <summary>The system's native London identifier respects summer time.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsesLocalSummerTime()
    {
        var now = new DateTimeOffset(2026, 7, 6, 9, 0, 0, TimeSpan.Zero);
        var window = new NodeAvailability(Monday, NineAm, FivePm, LondonZone);
        await Assert.That(window.AvailableUntil(now)).IsEqualTo(now.AddHours(SummerRemainingHours));
    }

    /// <summary>Skipped boundaries close the window; repeated boundaries choose the shorter interval.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConservativeDaylightSavingBoundaries()
    {
        var skipped = new NodeAvailability(1, HalfPastOne, ThreeAm, LondonZone);
        await Assert.That(skipped.AvailableUntil(new(2026, 3, 29, 1, 45, 0, TimeSpan.Zero))).IsNull();
        var repeated = new NodeAvailability(1, HalfPastOne, ThreeAm, LondonZone);
        await Assert.That(repeated.AvailableUntil(new(2026, 10, 25, 0, 45, 0, TimeSpan.Zero))).IsNull();
        await Assert.That(repeated.AvailableUntil(new(2026, 10, 25, 1, 45, 0, TimeSpan.Zero))).IsEqualTo(new(2026, 10, 25, 3, 0, 0, TimeSpan.Zero));
        var earlyClose = repeated with { FromMinute = 0, ToMinute = HalfPastOne };
        await Assert.That(earlyClose.AvailableUntil(new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero))).IsEqualTo(new(2026, 10, 25, 0, 30, 0, TimeSpan.Zero));
    }

    /// <summary>Descriptions expose remaining time and the next opening in UTC.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DescribesCurrentAndNextWindow()
    {
        var window = new NodeAvailability(Monday, NineAm, FivePm, "UTC");
        var now = new DateTimeOffset(2026, 12, 28, 16, 30, 0, TimeSpan.Zero);
        await Assert.That(window.Describe(now)).Contains("Mon 09:00–17:00 UTC");
        await Assert.That(window.Describe(now)).Contains("30 min left");
        await Assert.That(window.Describe(now)).Contains("until 2026-12-28 17:00 UTC");
        await Assert.That(window.Describe(now.AddHours(1))).Contains("next 2027-01-04 09:00 UTC");
    }
}
