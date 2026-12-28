// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Reporting;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks fleet CSV safety, coverage and estimates.</summary>
internal sealed class FleetCsvTests
{
    /// <summary>A UTC year used in the export fixtures.</summary>
    private const int Year = 2026;

    /// <summary>Exports quoted text, safe spreadsheet cells and clear coverage information.</summary>
    /// <returns>The export assertions.</returns>
    [Test]
    internal async Task WritesSafeCsvWithEstimatesAndCoverage()
    {
        const int month = 12;
        const int runs = 3;
        const int completed = 2;
        const int input = 100;
        const int output = 25;
        const int cached = 20;
        const int eligible = 80;
        const decimal estimate = 1.25M;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "fleet.csv");
        var project = Guid.NewGuid();
        var host = Guid.NewGuid();
        FleetRow[] rows =
        [
            new(Year, month, project, "=formula", "  +agent", "model,\"one\"", host, "@host", "\tinstall", runs, completed, completed, 1, input, output, cached, eligible, estimate, 1)
            {
                PartialReports = 1,
            },
        ];
        FleetCsv.Write(path, rows);

        var csv = await File.ReadAllTextAsync(path);
        await Assert.That(csv.Contains("MissingReports,MissingCache", StringComparison.Ordinal)).IsTrue();
        await Assert.That(csv.Contains("CachePercentKnown,EstimatedUsd,UnpricedRuns,PartialReports", StringComparison.Ordinal)).IsTrue();
        await Assert.That(csv.Contains("Billed", StringComparison.OrdinalIgnoreCase)).IsFalse();
        var expected = $"2026,12,{project:D},\"'=formula\",\"'  +agent\",\"model,\"\"one\"\"\",{host:D},\"'@host\",\"'\tinstall\",3,2,2,1,1,100,25,20,80,25,1.25,1,1";
        await Assert.That(csv.Contains(expected, StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Leaves unavailable cache percentages and estimates empty.</summary>
    /// <returns>The missing value assertions.</returns>
    [Test]
    internal async Task LeavesUnavailableValuesEmpty()
    {
        const int expectedLines = 2;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "missing.csv");
        FleetCsv.Write(path, [new(Year, 0, Guid.Empty, "project", "agent", "model", Guid.Empty, "host", "install", 1, 0, 0, 0, 0, 0, 0, 0, null, 0)]);

        var lines = await File.ReadAllLinesAsync(path);
        await Assert.That(lines.Length).IsEqualTo(expectedLines);
        await Assert.That(lines[1].EndsWith(",1,0,0,1,0,0,0,0,0,,,0,0", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Never replaces a pre-existing file.</summary>
    /// <returns>The preservation assertions.</returns>
    [Test]
    internal async Task RefusesToOverwrite()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "existing.csv");
        await File.WriteAllTextAsync(path, "original");

        await Assert.That(() => FleetCsv.Write(path, [])).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("original");
    }
}
