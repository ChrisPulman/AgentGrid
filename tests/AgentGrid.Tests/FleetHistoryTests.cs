// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Reporting;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>End-to-end coverage from provider counters through the Master and offline export.</summary>
[NotInParallel]
internal sealed class FleetHistoryTests
{
    /// <summary>Checks the same attribution after saving a real paired host log.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RetainsMeasuredRuns() => HeadlessApp.RunAsync(static async () =>
    {
        const int input = 1000;
        const int output = 200;
        const int cached = 500;
        using var folder = new TestFolder();
        await using var node = new TestNode("Studio");
        node.Driver.UsageReport = new(input, output, cached);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        var store = new MasterStore(folder.Path);
        await using (var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance))
        {
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
            var agent = main.Orchestrators[0];
            await Assert.That(main.SetAccount(new("Reporting", agent.HostId, agent.InstallationId, FakeDriver.Model, "low"))).IsEmpty();
            main.Composer.Prompt = "Check the counters.";
            await main.SendAsync();
            await Wait.UntilAsync(() => main.Selected is { IsActive: false, IsConfirmed: true });
            var report = main.OpenFleet();
            report.Configuration = """{"rates":[{"model":"fake-model","input":2,"output":4,"cached":1}],"pools":[]}""";
            report.SaveConfiguration();
            await Assert.That(report.Rows.Length).IsEqualTo(1);
            await Assert.That(report.Rows[0].Scope).Contains(FakeDriver.Model);
            await Assert.That(report.Rows[0].Cost).Contains("USD");
            await CheckDashboardAsync(report);
        }

        var saved = store.Load().Conversations;
        var samples = FleetHistory.Read(saved).Samples;
        await Assert.That(samples.Length).IsEqualTo(1);
        await Assert.That(samples[0].CachedInputTokens).IsEqualTo((long?)cached);
        var path = Path.Combine(folder.Path, "history.csv");
        await Assert.That(FleetHistory.Export(folder.Path, [path, "all", "monthly"])).IsEqualTo(0);
        var text = await File.ReadAllTextAsync(path);
        await Assert.That(text).Contains(FakeDriver.Model);
        await Assert.That(text.Contains("Check the counters.", StringComparison.Ordinal)).IsFalse();
        await Assert.That(FleetHistory.Export(folder.Path, [path])).IsEqualTo(1);
    });

    /// <summary>Invalid policies leave the prior configuration intact.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidSettingsLeaveRatesIntact()
    {
        using var folder = new TestFolder();
        var model = new FleetViewModel(folder.Path, static () => [], static () => []);
        model.SaveConfiguration();
        var original = model.Configuration;
        model.Configuration = """{"rates":[{"model":"bad","input":-1,"output":1,"cached":1}]}""";
        model.SaveConfiguration();
        await Assert.That(model.Status).Contains("nonnegative");
        await Assert.That(FleetPolicy.Load(folder.Path).Format()).IsEqualTo(original);
        const int invalidArguments = 2;
        await Assert.That(FleetHistory.Export(folder.Path, ["invalid", "unknown"])).IsEqualTo(invalidArguments);
    }

    /// <summary>Renders filters and validates coverage in the desktop control tree.</summary>
    /// <param name="report">Live model.</param>
    /// <returns>The test.</returns>
    private static async Task CheckDashboardAsync(FleetViewModel report)
    {
        var window = new FleetWindow(report);
        window.Show();
        try
        {
            report.Monthly = true;
            report.Filter = "unmatched-filter";
            await Assert.That(report.Rows).IsEmpty();
            report.Filter = FakeDriver.Model;
            await Assert.That(report.Rows.Length).IsEqualTo(1);
            await Assert.That(report.Rows[0].Cache).Contains("50");
            await Pictures.SaveAsync(window, "fleet-usage");
        }
        finally
        {
            window.Close();
        }
    }
}
