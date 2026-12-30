// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies the actual leader plan, selected worker and deadline sent across hosts.</summary>
internal sealed class WorkerAvailabilityTests
{
    /// <summary>All weekdays.</summary>
    private const int EveryDay = 127;

    /// <summary>Continuous coverage has no artificial weekly deadline for either role.</summary>
    /// <returns>The schedule and delegation checks.</returns>
    [Test]
    internal async Task ContinuousCoverageHasNoCutoff()
    {
        const int Boundary = 90;
        var now = new DateTimeOffset(2026, 3, 29, 1, 45, 0, TimeSpan.Zero);
        var schedule = new NodeAvailability(EveryDay, Boundary, Boundary, OperatingSystem.IsWindows() ? "GMT Standard Time" : "Europe/London");
        var node = new NodeProfile(Guid.NewGuid(), "id", "Node", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty) { Availability = schedule };
        var task = new SubTaskState();
        await Assert.That(schedule.AvailableUntil(now)).IsEqualTo(DateTimeOffset.MaxValue);
        await Assert.That(schedule.Describe(now)).IsEqualTo("Available all day, every day");
        await Assert.That(TaskRunner.LeaderStartDeadline(node, now)).IsNull();
        await Assert.That(task.StartBy(node, now)).IsNull();
        var invalid = node with { Availability = schedule with { TimeZoneId = "Invalid/Zone" } };
        await Assert.That(TaskRunner.LeaderStartDeadline(invalid, now)).IsEqualTo(DateTimeOffset.MinValue);
        await Assert.That(task.StartBy(invalid, now)).IsEqualTo(DateTimeOffset.MinValue);
    }

    /// <summary>Checks both the handoff margin and the default for a plan without an estimate.</summary>
    /// <returns>The deadline checks.</returns>
    [Test]
    internal async Task ReservesTimeForHandoff()
    {
        const int DefaultWithHandoff = 16;
        var now = DateTimeOffset.UnixEpoch;
        var node = new NodeProfile(Guid.NewGuid(), "id", "Node", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var task = new SubTaskState();
        await Assert.That(task.StartBy(node, now)).IsNull();
        node = node with { Availability = new(EveryDay, 0, DefaultWithHandoff, "UTC") };
        await Assert.That(task.StartBy(node, now)).IsEqualTo(now);
        await Assert.That(task.StartBy(node, now.AddSeconds(1))).IsEqualTo(DateTimeOffset.MinValue);
    }

    /// <summary>The receiving host can enforce a Master zone absent from its system database.</summary>
    /// <returns>The remote clock checks.</returns>
    [Test]
    internal async Task UsesMasterZoneAcrossOperatingSystems()
    {
        const string Name = "Test master zone";
        const int Hour = 60;
        var zone = TimeZoneInfo.CreateCustomTimeZone(Name, TimeSpan.FromHours(1), Name, Name);
        var schedule = new NodeAvailability(EveryDay, Hour, Hour + Hour, Name) { ZoneRules = zone.ToSerializedString() };
        var now = DateTimeOffset.UnixEpoch;
        await Assert.That(schedule.AvailableUntil(now)).IsEqualTo(now.AddHours(1));
        await Assert.That((schedule with { ZoneRules = "invalid" }).AvailableUntil(now)).IsNull();
    }

    /// <summary>A preferred worker must have enough time even if it is online.</summary>
    /// <returns>The delegation checks.</returns>
    [Test]
    internal async Task RoutesByExpectedFinish()
    {
        await using var grid = await TestGrid.StartAsync("Leader", "Short", "Long");
        const int LongWorker = 2;
        const int HalfHour = 30;
        const int Day = 1440;
        const string Prompt = FakeDriver.PlanMark + """
            {"tasks":[{"id":"a","node":"n1","estimatedMinutes":45,"prompt":"longer step"},{"id":"b","node":"n1","estimatedMinutes":5,"prompt":"short step","after":["a"]}]}
            """;
        var request = grid.Create(Prompt, [0], [1, LongWorker]);
        var minute = (int)TimeProvider.System.GetUtcNow().TimeOfDay.TotalMinutes;
        request.Workers[0] = request.Workers[0] with { Availability = new(EveryDay, (minute + Day - HalfHour) % Day, (minute + HalfHour) % Day, "UTC") };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        var leader = grid.Nodes[0].Driver.Requests.ToArray()[0];
        await Assert.That(leader.Instructions).Contains("estimatedMinutes");
        await Assert.That(leader.Prompt).Contains("Weekly availability:").And.Contains("min left");
        var shortRun = grid.Nodes[1].Driver.Requests.ToArray()[0];
        await Assert.That(shortRun.Prompt).Contains("short step");
        await Assert.That(shortRun.StartByUtc).IsNotNull();
        await Assert.That(shortRun.Instructions).Contains("before the window closes");
        await Assert.That(grid.Nodes[LongWorker].Driver.Requests.ToArray()[0].Prompt).Contains("longer step");
    }
}
