// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Reporting;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Checks historical run deduplication, periods, cache coverage, and explicit estimates.</summary>
internal sealed class FleetUsageTests
{
    /// <summary>The reported model.</summary>
    private const string Model = "model";

    /// <summary>A distinct fleet dimension value.</summary>
    private const string Other = "other";

    /// <summary>The UTC reporting year.</summary>
    private const int Year = 2030;

    /// <summary>The following local calendar year.</summary>
    private const int FollowingYear = 2031;

    /// <summary>The last calendar month.</summary>
    private const int December = 12;

    /// <summary>The local offset crossing the UTC year boundary.</summary>
    private const int OffsetHours = 2;

    /// <summary>The number of complete reports in a pair.</summary>
    private const int PairCount = 2;

    /// <summary>Two reports and one missing report.</summary>
    private const int ReportAndMissingCount = 3;

    /// <summary>The number of independently varied fleet dimensions.</summary>
    private const int DimensionCount = 7;

    /// <summary>The stale cumulative input count.</summary>
    private const long OlderInput = 4;

    /// <summary>The complete reported input count.</summary>
    private const long Input = 1_000_000;

    /// <summary>The complete reported output count.</summary>
    private const long Output = 100_000;

    /// <summary>The reported cached input count.</summary>
    private const long Cached = 200_000;

    /// <summary>An impossible cache count greater than input.</summary>
    private const long ExcessCache = 2_000_000;

    /// <summary>The uncached input price per million tokens.</summary>
    private const decimal InputPrice = 2;

    /// <summary>The output price per million tokens.</summary>
    private const decimal OutputPrice = 8;

    /// <summary>The estimate with a partial cache hit.</summary>
    private const decimal CachedEstimate = 2.6M;

    /// <summary>The combined estimate with known and unknown cache.</summary>
    private const decimal MixedEstimate = 5.4M;

    /// <summary>The estimate when all input is cached.</summary>
    private const decimal FullyCachedEstimate = 1.8M;

    /// <summary>Cumulative reports from a run are counted once, using the latest report.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LatestReportWins()
    {
        var sample = Sample();
        var older = sample with { InputTokens = OlderInput, Reported = sample.Reported.GetValueOrDefault().AddMinutes(-1) };
        var row = FleetUsage.Summarize([sample, older, sample], [new(Model, InputPrice, OutputPrice, 1)], Year, monthly: false)[0];
        await Assert.That(row.Runs).IsEqualTo(1);
        await Assert.That(row.Reports).IsEqualTo(1);
        await Assert.That(row.Finished).IsEqualTo(1);
        await Assert.That(row.InputTokens).IsEqualTo(Input);
        await Assert.That(row.CachedInputTokens).IsEqualTo(Cached);
        await Assert.That(row.EstimatedUsd).IsEqualTo(CachedEstimate);
    }

    /// <summary>UTC start dates, rather than report dates or local time, define periods.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UtcPeriodsAreUsed()
    {
        var sample = Sample() with { Started = new(FollowingYear, 1, 1, 0, 30, 0, TimeSpan.FromHours(OffsetHours)) };
        var rows = FleetUsage.Summarize([sample], [], Year, monthly: true);
        await Assert.That(rows.Length).IsEqualTo(1);
        await Assert.That(rows[0].Year).IsEqualTo(Year);
        await Assert.That(rows[0].Month).IsEqualTo(December);
        await Assert.That(FleetUsage.Summarize([sample], [], FollowingYear, monthly: false).Length).IsEqualTo(0);
    }

    /// <summary>Unknown cache and entirely missing reports retain distinct coverage counts.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingReportsAndCacheStayVisible()
    {
        var sample = Sample();
        var missing = sample with
        {
            RunId = Guid.NewGuid(),
            InputTokens = null,
            OutputTokens = null,
            CachedInputTokens = null,
            Reported = null,
            Finished = false,
        };
        var unknown = sample with { RunId = Guid.NewGuid(), CachedInputTokens = null };
        var row = FleetUsage.Summarize([sample, missing, unknown], [new(Model, InputPrice, OutputPrice, 1)], 0, monthly: false)[0];
        await Assert.That(row.Runs).IsEqualTo(ReportAndMissingCount);
        await Assert.That(row.Reports).IsEqualTo(PairCount);
        await Assert.That(row.MissingCache).IsEqualTo(1);
        await Assert.That(row.CacheEligibleInputTokens).IsEqualTo(Input);
        await Assert.That(row.EstimatedUsd).IsEqualTo(MixedEstimate);
    }

    /// <summary>No provider price is guessed, and explicit free rates remain valid estimates.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingAndFreePricesAreDistinct()
    {
        var sample = Sample();
        var missing = FleetUsage.Summarize([sample], [], 0, monthly: false)[0];
        var free = FleetUsage.Summarize([sample], [new("MODEL", 0, 0, 0)], 0, monthly: false)[0];
        await Assert.That(missing.UnpricedRuns).IsEqualTo(1);
        await Assert.That(missing.EstimatedUsd is null).IsTrue();
        await Assert.That(free.UnpricedRuns).IsEqualTo(0);
        await Assert.That(free.EstimatedUsd).IsEqualTo(0M);
    }

    /// <summary>Host, installation, model, agent and project dimensions stay separate.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FleetDimensionsStaySeparate()
    {
        var sample = Sample();
        UsageSample[] samples =
        [
            sample,
            sample with { RunId = Guid.NewGuid(), HostId = Guid.NewGuid() },
            sample with { RunId = Guid.NewGuid(), InstallationId = Other },
            sample with { RunId = Guid.NewGuid(), Model = Other },
            sample with { RunId = Guid.NewGuid(), Agent = Other },
            sample with { RunId = Guid.NewGuid(), ProjectId = Guid.NewGuid() },
            sample with { RunId = Guid.NewGuid(), Started = sample.Started.AddYears(1) },
        ];
        await Assert.That(FleetUsage.Summarize(samples, [], 0, monthly: false).Length).IsEqualTo(DimensionCount);
    }

    /// <summary>Only valid counts are aggregated, and cache cannot exceed input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidCountsDoNotInventUsage()
    {
        var sample = Sample() with { CachedInputTokens = ExcessCache };
        var invalid = sample with { RunId = Guid.NewGuid(), InputTokens = -1 };
        var row = FleetUsage.Summarize([sample, invalid], [new(Model, InputPrice, OutputPrice, 1)], 0, monthly: false)[0];
        await Assert.That(row.Runs).IsEqualTo(PairCount);
        await Assert.That(row.Reports).IsEqualTo(1);
        await Assert.That(row.CachedInputTokens).IsEqualTo(Input);
        await Assert.That(row.EstimatedUsd).IsEqualTo(FullyCachedEstimate);
    }

    /// <summary>Large telemetry saturates without wrapping and exposes incomplete precision.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HugeCountersAreBounded()
    {
        var sample = Sample() with { InputTokens = long.MaxValue, OutputTokens = long.MaxValue, CachedInputTokens = 0 };
        var other = sample with { RunId = Guid.NewGuid() };
        var row = FleetUsage.Summarize([sample, other], [new(Model, decimal.MaxValue, decimal.MaxValue, 0)], 0, monthly: false)[0];
        await Assert.That(row.InputTokens).IsEqualTo(long.MaxValue);
        await Assert.That(row.OutputTokens).IsEqualTo(long.MaxValue);
        await Assert.That(row.EstimatedUsd).IsEqualTo(decimal.MaxValue);
        await Assert.That(row.PartialReports).IsEqualTo(PairCount);
    }

    /// <summary>Identical timestamps cannot erase the terminal state of a physical run.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DuplicateTimestampRetainsFinished()
    {
        var sample = Sample();
        var active = sample with { Finished = false };
        var row = FleetUsage.Summarize([sample, active], [], 0, monthly: false)[0];
        await Assert.That(row.Runs).IsEqualTo(1);
        await Assert.That(row.Finished).IsEqualTo(1);
    }

    /// <summary>Creates a fully reported physical run.</summary>
    /// <returns>The sample.</returns>
    private static UsageSample Sample() =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "host",
            "installation",
            "agent",
            Model,
            Guid.NewGuid(),
            "project",
            new(Year, 6, 1, 0, 0, 0, TimeSpan.Zero),
            new(Year, 6, 1, 1, 0, 0, TimeSpan.Zero),
            Input,
            Output,
            Cached,
            Finished: true);
}
