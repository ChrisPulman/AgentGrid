// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the leader's weekly window before starting each action.</summary>
internal sealed class LeaderAvailabilityTests
{
    /// <summary>The weekday mask for Monday.</summary>
    private const int Monday = 2;

    /// <summary>Noon expressed in minutes since midnight.</summary>
    private const int NoonMinute = 720;

    /// <summary>The closing minute of the short boundary-test window.</summary>
    private const int ShortWindowEnd = 722;

    /// <summary>The closing minute of the hour-long test window.</summary>
    private const int HourWindowEnd = 780;

    /// <summary>The start deadline leaves one minute of the hour-long window.</summary>
    private const int LatestStartMinutes = 59;

    /// <summary>The first grid host.</summary>
    private const string North = "North";

    /// <summary>A request requiring one leader answer.</summary>
    private const string AnswerPrompt = "answer";

    /// <summary>A scheduled turn needs a minute, including exactly one minute.</summary>
    /// <param name="seconds">Seconds after noon.</param>
    /// <param name="expected">Whether a turn can start.</param>
    /// <returns>The assertions.</returns>
    [Test]
    [Arguments(0, true)]
    [Arguments(60, true)]
    [Arguments(61, false)]
    [Arguments(120, false)]
    internal async Task EnforcesMinimumRemainingWindow(int seconds, bool expected)
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero).AddSeconds(seconds);
        var leader = Profile() with { Availability = new(Monday, NoonMinute, ShortWindowEnd, "UTC") };
        await Assert.That(TaskRunner.CanStartLeader(leader, now)).IsEqualTo(expected);
    }

    /// <summary>Unscheduled profiles retain unrestricted starts.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task UnscheduledLeaderHasNoStartDeadline()
    {
        var now = DateTimeOffset.UnixEpoch;
        await Assert.That(TaskRunner.CanStartLeader(Profile(), now)).IsTrue();
        await Assert.That(TaskRunner.LeaderStartDeadline(Profile(), now)).IsNull();
    }

    /// <summary>Closed or malformed schedules cannot turn into an unrestricted queued request.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ClosedWindowHasPastStartDeadline()
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var leader = Profile() with { Availability = new(0, 0, 0, "UTC") };
        await Assert.That(TaskRunner.CanStartLeader(leader, now)).IsFalse();
        await Assert.That(TaskRunner.LeaderStartDeadline(leader, now)).IsEqualTo(DateTimeOffset.MinValue);
    }

    /// <summary>The scheduler deadline preserves the leader's one-minute reserve.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task DeadlineLeavesOneMinuteForLeader()
    {
        var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        var leader = Profile() with { Availability = new(Monday, NoonMinute, HourWindowEnd, "UTC") };
        await Assert.That(TaskRunner.LeaderStartDeadline(leader, now)).IsEqualTo(now.AddMinutes(LatestStartMinutes));
    }

    /// <summary>A closed leader yields to another ready selected profile.</summary>
    /// <returns>The grid exercise.</returns>
    [Test]
    internal async Task ClosedLeaderSelectsReadyAlternative()
    {
        await using var grid = await TestGrid.StartAsync(North, "South");
        var request = grid.Create(AnswerPrompt, [0, 1], []);
        request.Orchestrators[0] = request.Orchestrators[0] with { Availability = new(0, 0, 0, "UTC") };
        _ = grid.Masters[0].Link.StartTask(request);
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == request.TaskId));
        _ = grid.Masters[1].Link.AttachRun(request.TaskId, 0);
        await grid.Masters[1].ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(grid.Nodes[0].Driver.Requests.Count).IsEqualTo(0);
        await Assert.That(grid.Nodes[1].Driver.Requests.Count).IsGreaterThan(0);
    }

    /// <summary>A closed roster remains queued with an explanation and starts no leader action.</summary>
    /// <returns>The grid exercise.</returns>
    [Test]
    internal async Task ClosedRosterWaitsWithoutStartingLeader()
    {
        await using var grid = await TestGrid.StartAsync(North);
        var request = grid.Create(AnswerPrompt, [0], []);
        request.Orchestrators[0] = request.Orchestrators[0] with { Availability = new(0, 0, 0, "UTC") };
        _ = grid.Masters[0].Link.StartTask(request);
        var observer = grid.Masters[0].Observer;
        await Wait.UntilAsync(() => observer.GetMessage(request.TaskId).Contains("availability window", StringComparison.Ordinal));
        await Assert.That(observer.GetPhase(request.TaskId)).IsEqualTo(RunPhase.Queued);
        await Assert.That(grid.Nodes[0].Driver.Requests.Count).IsEqualTo(0);
    }

    /// <summary>Availability fallback can select a different profile of the same physical agent.</summary>
    /// <returns>The grid exercise.</returns>
    [Test]
    internal async Task SameHostAlternativeCanLead()
    {
        await using var grid = await TestGrid.StartAsync(North);
        var request = grid.Create(AnswerPrompt, [0, 0], []);
        request.Orchestrators[0] = request.Orchestrators[0] with { Availability = new(0, 0, 0, "UTC") };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(grid.Nodes[0].Driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>Creates an unrestricted profile for clock boundary checks.</summary>
    /// <returns>The selected node.</returns>
    private static NodeProfile Profile() => new(Guid.NewGuid(), "agent", "Leader", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
}
