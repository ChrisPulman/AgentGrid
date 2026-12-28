// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks the local evidence boundary and independent approvals.</summary>
[NotInParallel]
internal sealed class DiagnosticsTests
{
    /// <summary>Approval is single-use and revocable for every destination.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SeparateApprovals()
    {
        var drafts = new List<string>();
        var issues = new List<string>();
        var model = new DiagnosticsViewModel(
            static () => [],
            new(TimeProvider.System),
            text =>
            {
                drafts.Add(text);
                return true;
            },
            text =>
            {
                issues.Add(text);
                return Task.FromResult(true);
            });
        model.ReviewIssue();
        await Assert.That(model.Approval).Contains(model.Evidence);
        model.Cancel();
        await model.ConfirmAsync();
        await Assert.That(issues).IsEmpty();
        model.ReviewInvestigation();
        model.ReviewIssue();
        await Assert.That(drafts).IsEmpty();
        await model.ConfirmAsync();
        await model.ConfirmAsync();
        await Assert.That(drafts.Count).IsEqualTo(1);
        await Assert.That(drafts[0]).Contains(SettingsViewModel.Version);
        await Assert.That(issues).IsEmpty();
        model.ReviewIssue();
        await model.ConfirmAsync();
        await Assert.That(issues.Count).IsEqualTo(1);
        await Assert.That(issues[0]).Contains(model.Evidence);
    }

    /// <summary>Export writes just the approval snapshot. Existing files survive retries.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExportsOnlyPreview()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "support.zip");
        var model = new DiagnosticsViewModel(static () => [], new(TimeProvider.System), static _ => false, static _ => Task.FromResult(false));
        model.ReviewExport(path);
        model.ClearTimings();
        await model.ConfirmAsync();
        await Assert.That(File.Exists(path)).IsFalse();
        var preview = model.Evidence;
        model.ReviewExport(path);
        await Assert.That(File.Exists(path)).IsFalse();
        await model.ConfirmAsync();
        var original = await File.ReadAllBytesAsync(path);
        await using var archive = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        await Assert.That(archive.Entries.Count).IsEqualTo(1);
        using var reader = new StreamReader(await archive.Entries[0].OpenAsync());
        await Assert.That(await reader.ReadToEndAsync()).IsEqualTo(preview);
        model.ReviewExport(path);
        await model.ConfirmAsync();
        await Assert.That(model.Status).Contains("failed");
        await Assert.That(await File.ReadAllBytesAsync(path)).IsEquivalentTo(original);
    }

    /// <summary>A restored provider invalidates consent. A fresh review can repair a missing catalog.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RechecksRepair() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode("Repair");
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var host = main.Hosts[0];
        await Wait.UntilAsync(() => host.IsOnline && host.Nodes.Count > 0);
        var known = host.Nodes[0];
        host.Nodes.Clear();
        var model = main.Diagnostics(static _ => Task.FromResult(false));
        await Assert.That(model.CanRepair).IsTrue();
        model.ReviewRepair();
        host.Nodes.Add(known);
        await model.ConfirmAsync();
        await Assert.That(model.Status).Contains("not applied");
        host.Nodes.Clear();
        model.Refresh();
        model.ReviewRepair();
        await model.ConfirmAsync();
        await Assert.That(model.Status).Contains("rescan requested");
        await Assert.That(host.Nodes.Count).IsGreaterThan(0);
    });

    /// <summary>Exercises a paired node with sensitive labels and preserves unsent prompts.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RedactsPairedHost() => HeadlessApp.RunAsync(static async () =>
    {
        const string marker = "Sensitive-Host-Label";
        using var folder = new TestFolder();
        await using var node = new TestNode(marker);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
        main.Composer.Prompt = marker;
        var model = main.Diagnostics(static _ => Task.FromResult(false));
        var window = new DiagnosticsWindow(model);
        window.Show();
        try
        {
            await Assert.That(model.Hosts[0]).Contains(marker);
            await Assert.That(model.Evidence.Contains(marker, StringComparison.Ordinal)).IsFalse();
            await Assert.That(model.Evidence.Contains(node.Settings.Id.ToString("D"), StringComparison.OrdinalIgnoreCase)).IsFalse();
            await Pictures.SaveAsync(window, "diagnostics-health");
            model.ReviewInvestigation();
            await model.ConfirmAsync();
            await Assert.That(main.Composer.Prompt).IsEqualTo(marker);
            main.Composer.Prompt = string.Empty;
            model.ReviewInvestigation();
            await model.ConfirmAsync();
            await Assert.That(main.Composer.Prompt).Contains(model.Version);
            await Assert.That(node.Driver.Requests.IsEmpty).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
