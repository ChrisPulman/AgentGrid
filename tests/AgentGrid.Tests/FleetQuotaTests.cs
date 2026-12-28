// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Reporting;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks account pooling, freshness and bounded local import.</summary>
internal sealed class FleetQuotaTests
{
    /// <summary>Counts one shared account window even when multiple providers report it.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task SharedPoolKeepsLatestObservationPerWindow()
    {
        const decimal latest = 40;
        const decimal previous = 30;
        const decimal daily = 10;
        const int windows = 2;
        var now = TimeProvider.System.GetUtcNow();
        var sample = new QuotaSample { PoolId = "shared", Window = "weekly", Provider = "Codex", ObservedAt = now, UsedPercent = latest };
        var rows = FleetQuota.Aggregate(
            [sample with { ObservedAt = now.AddMinutes(-1), UsedPercent = previous }, sample with { Provider = "Other" }, sample with { Window = "daily", UsedPercent = daily }],
            now);
        await Assert.That(rows.Length).IsEqualTo(windows);
        await Assert.That(rows[1].UsedPercent).IsEqualTo((decimal?)latest);
        await Assert.That(rows[1].Details).Contains("Other");
    }

    /// <summary>Retains reset-expired and missing values as stale or partial, never free capacity.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task UnknownAndExpiredRemainVisible()
    {
        var now = TimeProvider.System.GetUtcNow();
        const decimal almostFull = 90;
        var sample = new QuotaSample { PoolId = "one", Window = "weekly", ObservedAt = now, ResetsAt = now.AddMinutes(-1), UsedPercent = almostFull };
        var rows = FleetQuota.Aggregate([null, sample, sample with { PoolId = "two", ResetsAt = null, UsedPercent = null }], now);
        await Assert.That(rows[0].IsStale).IsTrue();
        await Assert.That(rows[1].IsPartial).IsTrue();
        await Assert.That(rows[1].UsedPercent).IsNull();
        await Assert.That(rows[0].Details).Contains("observed");
        await Assert.That(rows[0].Details).Contains("resets");
    }

    /// <summary>Rejects invalid records without returning a partly trusted array.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task InvalidImportIsSafe()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "quotas.json");
        await File.WriteAllTextAsync(path, "[{\"poolId\":\"a\",\"window\":\"week\",\"observedAt\":\"2026-12-28T00:00:00Z\",\"usedPercent\":101}]");
        var result = FleetQuotaImport.Read(path);
        await Assert.That(result.Samples).IsEmpty();
        await Assert.That(result.Error).IsNotEmpty();
        await File.WriteAllTextAsync(path, "[{\"poolId\":\"a\",\"window\":\"week\",\"observedAt\":\"2026-12-28T00:00:00Z\",\"usedPercent\":42}]");
        result = FleetQuotaImport.Read(path);
        await Assert.That(result.Error).IsEmpty();
        await Assert.That(result.Samples.Length).IsEqualTo(1);
    }
}
