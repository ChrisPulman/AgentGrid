// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Automation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs scheduled deliveries through a Master connected to an authenticated node.</summary>
internal sealed class AutomationMasterTests
{
    /// <summary>Checks that recurring deliveries reuse the selected provider conversation.</summary>
    /// <returns>The window test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReuseSession() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
        var time = new ManualTime();
        time.Advance(new DateTimeOffset(2026, 12, 28, 8, 0, 0, TimeSpan.Zero) - time.GetUtcNow());
        var router = new AutomationCoordinator(folder.Path, main, main, time);
        var window = new AutomationWindow(router);
        window.Show();
        try
        {
            var editor = (AutomationViewModel)window.DataContext!;
            var tabs = window.FindControl<TabControl>("AutomationTabs")!;
            tabs.SelectedIndex = 1;
            editor.Name = "Weekday release review";
            editor.Prompt = "Summarize changes since the previous review.";
            editor.Cron = "0 9 * * 1-5";
            editor.Zone = "UTC";
            editor.Reuse = true;
            await Pictures.SaveAsync(window, "automation-editor");
            window.OnCreate(window, new());
            await Assert.That(tabs.SelectedIndex).IsZero();
            await Assert.That(router.Routes).HasSingleItem();
            node.Driver.Answers.Enqueue("First review completed.");
            node.Driver.Answers.Enqueue("Second review completed.");
            await RunNextAsync(main, time, router);
            await RunNextAsync(main, time, router);
            await Assert.That(node.Driver.Requests.Count).IsEqualTo(1 + 1);
            await Assert.That(node.Driver.Requests.ToArray()[1].SessionId).IsEqualTo("session-1");
            await Assert.That(editor.History.Length).IsEqualTo(1 + 1);
            await Pictures.SaveAsync(window, "automation-history");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A real node must block a dirty tree and recheck it on retry.</summary>
    /// <returns>The precheck test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task VerifyGitPrecheck() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Review", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady && main.Projects.Selected.Place is not null);
        var clock = new ManualTime();
        var router = new AutomationCoordinator(folder.Path, main, main, clock);
        router.Create(new("Review", "Check checkout", "cron", "* * * * *", "UTC", string.Empty, string.Empty, string.Empty, false, true, string.Empty));
        var original = repository.Read(TestRepository.FileName);
        repository.Write(TestRepository.FileName, "Pending changes");
        clock.Advance(TimeSpan.FromMinutes(1));
        await router.TickAsync();
        await Assert.That(router.Deliveries[0].Status).IsEqualTo("Blocked");
        await Assert.That(node.Driver.Requests).IsEmpty();
        repository.Write(TestRepository.FileName, original);
        router.Retry(router.Deliveries[0].Id);
        await router.TickAsync();
        await Assert.That(router.Deliveries[^1].Status).IsEqualTo("Running").Because(router.Deliveries[^1].Detail);
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1 && main.Threads.Count > 0 && !main.Threads[0].IsActive);
        await router.TickAsync();
        await Assert.That(router.Deliveries[^1].Status).IsEqualTo("Completed");
    });

    /// <summary>Advances to one occurrence and observes its actual terminal status.</summary>
    /// <param name="main">Master.</param>
    /// <param name="clock">Controlled time.</param>
    /// <param name="router">Delivery ledger.</param>
    /// <returns>The check.</returns>
    private static async Task RunNextAsync(MainViewModel main, ManualTime clock, AutomationCoordinator router)
    {
        clock.Advance(router.Routes[0].Due - clock.GetUtcNow());
        await router.TickAsync();
        var delivery = router.Deliveries[^1];
        await Assert.That(delivery.Status).IsEqualTo("Running").Because(delivery.Detail);
        await Wait.UntilAsync(() => main.Threads.Count > 0 && main.Threads[0].TaskId == delivery.ChildId && !main.Threads[0].IsActive);
        await router.TickAsync();
        await Assert.That(router.Deliveries[^1].Status).IsEqualTo("Completed");
    }
}
