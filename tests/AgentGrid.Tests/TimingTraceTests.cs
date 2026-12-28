// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Diagnostics;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bounded, anonymous local timing observations.</summary>
internal sealed class TimingTraceTests
{
    /// <summary>The second event sequence.</summary>
    private const uint SecondSequence = 2;

    /// <summary>The third event sequence.</summary>
    private const uint ThirdSequence = 3;

    /// <summary>The fourth event sequence.</summary>
    private const uint FourthSequence = 4;

    /// <summary>The fifth event sequence.</summary>
    private const uint FifthSequence = 5;

    /// <summary>The sixth event sequence.</summary>
    private const uint SixthSequence = 6;

    /// <summary>The seventh event sequence.</summary>
    private const uint SeventhSequence = 7;

    /// <summary>The short multi-second observation interval.</summary>
    private const int ShortSeconds = 2;

    /// <summary>The longer observation interval.</summary>
    private const int LongSeconds = 3;

    /// <summary>The trace retention interval in minutes.</summary>
    private const int RetentionMinutes = 15;

    /// <summary>Text that must never enter a trace.</summary>
    private const string PrivateText = "private";

    /// <summary>Phase spans and first output use the local monotonic clock without copying text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReportsObservationSpansWithoutIdentifiers()
    {
        var clock = new ManualTime();
        var trace = new TimingTrace(clock);
        var host = Guid.NewGuid();
        var lane = new LaneKey(Guid.NewGuid(), 0);
        trace.Observe(Phase(host, lane, RunPhase.Queued, 1));
        clock.Advance(TimeSpan.FromSeconds(ShortSeconds));
        trace.Observe(Phase(host, lane, RunPhase.Starting, SecondSequence));
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Observe(new(host, FeedKind.Answer, lane, 0, new StringBuilder("secret prompt"), "secret output") { Sequence = ThirdSequence });
        var report = trace.Describe();
        await Assert.That(report).Contains("trace host 1 Queued: count=1; elapsed=2000.0 ms");
        await Assert.That(report).Contains("first-output: count=1; elapsed=3000.0 ms");
        await Assert.That(report).DoesNotContain(host.ToString());
        await Assert.That(report).DoesNotContain(lane.RunId.ToString());
        await Assert.That(report).DoesNotContain("secret");
        await Assert.That(report).Contains("not remote execution durations");
    }

    /// <summary>Replay and repeated phases do not reset phase residence.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IgnoresReplayAndRepeatedPhases()
    {
        var clock = new ManualTime();
        var trace = new TimingTrace(clock);
        var host = Guid.NewGuid();
        var lane = new LaneKey(Guid.NewGuid(), 0);
        trace.Observe(Phase(host, lane, RunPhase.Running, FifthSequence));
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Observe(Phase(host, lane, RunPhase.Queued, FourthSequence));
        trace.Observe(Phase(host, lane, RunPhase.Running, SixthSequence));
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Observe(Phase(host, lane, RunPhase.Paused, SeventhSequence));
        var report = trace.Describe();
        await Assert.That(report).Contains("Running: count=1; elapsed=2000.0 ms");
        await Assert.That(report).DoesNotContain("Queued:");
    }

    /// <summary>Phase ordering is not assumed when a run pauses and resumes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AggregatesResumedPhases()
    {
        var clock = new ManualTime();
        var trace = new TimingTrace(clock);
        var host = Guid.NewGuid();
        var lane = new LaneKey(Guid.NewGuid(), 0);
        trace.Observe(Phase(host, lane, RunPhase.Running, 1));
        clock.Advance(TimeSpan.FromSeconds(1));
        trace.Observe(Phase(host, lane, RunPhase.Paused, SecondSequence));
        clock.Advance(TimeSpan.FromSeconds(ShortSeconds));
        trace.Observe(Phase(host, lane, RunPhase.Running, ThirdSequence));
        clock.Advance(TimeSpan.FromSeconds(LongSeconds));
        trace.Observe(Phase(host, lane, RunPhase.Completed, FourthSequence));
        await Assert.That(trace.Describe()).Contains(
            "Running: count=2; elapsed=4000.0 ms; mean=2000.0 ms; worst=3000.0 ms");
    }

    /// <summary>Report generation also expires retained identities and spans.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExpiresAndClearsState()
    {
        var clock = new ManualTime();
        var trace = new TimingTrace(clock);
        var host = Guid.NewGuid();
        var lane = new LaneKey(Guid.NewGuid(), 0);
        trace.Observe(Phase(host, lane, RunPhase.Running, 1));
        trace.Observe(Phase(host, lane, RunPhase.Completed, SecondSequence));
        clock.Advance(TimeSpan.FromMinutes(RetentionMinutes));
        await Assert.That(trace.Describe()).Contains("Retained samples: 0; tracked lanes: 0;");
        trace.Observe(Phase(host, lane, RunPhase.Queued, 1));
        trace.Clear();
        await Assert.That(trace.Describe()).Contains("Retained samples: 0; tracked lanes: 0;");
    }

    /// <summary>Many identities and completed spans remain subject to fixed memory bounds.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BoundsLanesAndSamples()
    {
        const int Observations = 300;
        var trace = new TimingTrace(new ManualTime());
        var host = Guid.NewGuid();
        for (var index = 0; index < Observations; index++)
        {
            var lane = new LaneKey(Guid.NewGuid(), 0);
            trace.Observe(Phase(host, lane, RunPhase.Queued, 1));
            trace.Observe(Phase(host, lane, RunPhase.Running, SecondSequence));
        }

        await Assert.That(trace.Describe()).Contains("Retained samples: 256; tracked lanes: 128;");
    }

    /// <summary>Unknown phase values and ordinary event payloads cannot become report categories.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUntrustedCategoriesAndEmptyOutput()
    {
        var trace = new TimingTrace(new ManualTime());
        var host = Guid.NewGuid();
        var lane = new LaneKey(Guid.NewGuid(), 0);
        trace.Observe(Phase(host, lane, (RunPhase)int.MaxValue, 1));
        trace.Observe(new(host, FeedKind.Activity, lane, 0, new StringBuilder(PrivateText), PrivateText));
        trace.Observe(new(host, FeedKind.Answer, lane, 0, new StringBuilder(), null) { Sequence = SecondSequence });
        await Assert.That(trace.Describe()).Contains("Retained samples: 0;");
        await Assert.That(trace.Describe()).DoesNotContain(PrivateText);
    }

    /// <summary>Creates a phase event without retaining a user message.</summary>
    /// <param name="host">The host identity.</param>
    /// <param name="lane">The lane identity.</param>
    /// <param name="phase">The phase.</param>
    /// <param name="sequence">The event sequence.</param>
    /// <returns>The phase event.</returns>
    private static FeedEvent Phase(Guid host, LaneKey lane, RunPhase phase, uint sequence) =>
        new(host, FeedKind.Phase, lane, 0, null, new PhaseChange(phase)) { Sequence = sequence };
}
