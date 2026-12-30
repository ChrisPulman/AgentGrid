// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the cross-project inbox through a real host and durable master state.</summary>
[NotInParallel]
internal sealed class InboxTests
{
    /// <summary>The local destination for grouping only.</summary>
    private const string DestinationName = "Inbox destination";

    /// <summary>The host of the conversations.</summary>
    private const string Host = "Inbox computer";

    /// <summary>The conversation shown in the inbox.</summary>
    private const string Prompt = "Review the inbox changes";

    /// <summary>Opening a partially answered deck keeps replies with the orchestrator and identifies the requesting worker.</summary>
    /// <returns>The inbox navigation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CurrentQuestionLane() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        var host = Guid.NewGuid();
        var summary = new RunSummary(Guid.NewGuid(), true, host, 0, RunPhase.Running, "Test the Windows and Linux builds");
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, main);
        main.Threads.Add(thread);
        foreach (var name in (string[])["Windows", "Linux"])
        {
            var key = new LaneKey(summary.RunId, thread.Lanes.Count);
            var lane = new LaneViewModel(key, new($"Build for {name}", $"Agent {name}", $"{name} host", string.Empty, "Build"));
            thread.Lanes.Add(lane);
            var approval = new ApprovalViewModel(lane, 1, new(new("Question", "Which configuration?"), [new("Build", $"Which {name} build?", false, [])]));
            thread.Approvals.Add(approval);
            thread.Questions.Add(approval);
        }

        thread.Questions.Refuse();
        main.Inbox.Show();
        const string linuxHost = "Linux host";
        var target = thread.Questions.Current!.Approval;
        var row = main.Inbox.Rows[0];
        await Assert.That(target.Lane.Node).IsEqualTo("Agent Linux");
        await Assert.That(row.ActionLabel).IsEqualTo("Question for you");
        await Assert.That(row.EventText).IsEqualTo(target.Title);
        await Assert.That(row.Detail).Contains(linuxHost);
        thread.SelectedLane = target.Lane;
        row.Open();
        await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
        thread.Questions.Back();
        await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
        thread.Questions.Refuse();
        await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
        thread.SelectedLane = target.Lane;
        main.Composer.Prompt = "Keep this message for Linux";
        thread.Questions.Back();
        main.Inbox.OpenNotice(thread);
        await Assert.That(thread.SelectedLane).IsSameReferenceAs(target.Lane);
        main.Composer.Prompt = string.Empty;
        thread.Questions.Refuse();
        main.Inbox.Show();
        main.Inbox.Host = linuxHost;
        thread.Questions.Back();
        await Wait.UntilAsync(() => main.Inbox.Hosts.Contains("Windows host"));
        await Assert.That(main.Inbox.Hosts).Contains(linuxHost);
        main.Inbox.OpenNotice(thread);
        await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
        await Assert.That(thread.Approvals.Count).IsEqualTo(thread.Lanes.Count - 1);
    });

    /// <summary>Triage and logical project grouping survive reopening the master.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TriageSurvivesRestart() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [new(Guid.NewGuid(), DestinationName, string.Empty, [])] });
        Guid task;
        await using (var main = CreateMain(store, node, themes))
        {
            await StartAsync(main);
            task = main.Threads[0].TaskId;
            main.Inbox.Show();
            main.Inbox.State = "All";
            await Wait.UntilAsync(() => main.Inbox.Rows.Length == 1);
            var row = main.Inbox.Rows[0];
            await Assert.That(row.Title).Contains(Prompt);
            row.ToggleMute();
            row.TogglePin();
            row.ToggleSnooze();
            row.ToggleSettled();
            row.ToggleArchive();
            row.Destination = DestinationName;
            main.Inbox.Refresh();
            await Assert.That(main.Inbox.Rows[0].Destination).IsEqualTo(DestinationName);
            await Assert.That(main.Inbox.Rows[0]).IsSameReferenceAs(row);
            row.Move();
            await Assert.That(main.Threads[0].TaskId).IsEqualTo(task);
        }

        await using var restored = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => restored.Threads.Count == 1);
        restored.Inbox.Show();
        restored.Inbox.State = "All";
        await Wait.UntilAsync(() => restored.Inbox.Rows.Length == 1);
        var saved = restored.Inbox.Rows[0];
        await Assert.That(saved.Flags).Contains("Pinned").And.Contains("Snoozed").And.Contains("Settled").And.Contains("Archived");
        await Assert.That(saved.Muted).IsTrue();
        await Assert.That(restored.Threads[0].Project).IsNull();
        await Assert.That(saved.Detail).Contains(DestinationName);
        foreach (var state in (string[])["Pinned", "Snoozed", "Settled", "Archived"])
        {
            restored.Inbox.State = state;
            await Assert.That(restored.Inbox.Rows.Length).IsEqualTo(1);
        }

        saved.ToggleSnooze();
        saved.ToggleSettled();
        saved.ToggleArchive();
        restored.Inbox.Reset();
        await Assert.That(restored.Inbox.Rows.Length).IsEqualTo(1);
        restored.Inbox.Rows[0].Open();
        await Assert.That(restored.Selected!.TaskId).IsEqualTo(task);
    });

    /// <summary>Filters compose, reset to the normal inbox, and follow explicit read changes.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FiltersAndReadState() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await StartAsync(main);
        main.Inbox.Show();
        main.Inbox.State = "All";
        await Wait.UntilAsync(() => main.Inbox.Rows.Length == 1);
        await Assert.That(main.Inbox.Hosts).Contains(Host);
        main.Inbox.Host = Host;
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        main.Inbox.Project = "Missing project";
        await Assert.That(main.Inbox.Projects).Contains("Missing project");
        await Assert.That(main.Inbox.Rows).IsEmpty();
        main.Inbox.Reset();
        await Assert.That((main.Inbox.Host, main.Inbox.Project, main.Inbox.Agent, main.Inbox.State)).IsEqualTo(("All", "All", "All", "Inbox"));
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        var row = main.Inbox.Rows[0];
        if (!row.Unread)
        {
            row.ToggleRead();
        }

        main.Inbox.State = "Unread";
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        main.Inbox.Rows[0].ToggleRead();
        await Assert.That(main.Inbox.Rows).IsEmpty();
        main.Inbox.Reset();
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "inbox-dark");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Pending approval stays visible despite snooze, settlement, archive and project mute.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ApprovalCannotBeHidden() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using (var original = CreateMain(store, node, themes))
        {
            await Wait.UntilAsync(() => original.Orchestrators.Count == 1);
            original.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Write a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n";
            await original.SendAsync();
            await Wait.UntilAsync(() => original.Threads[0].Approvals.Count == 1);
            original.Threads[0].Rename("Write a project health check");
            original.Inbox.Show();
            original.Inbox.Rows[0].ToggleMute();
            original.Inbox.Rows[0].ToggleArchive();
        }

        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var thread = main.Threads[0];
        main.Inbox.Show();
        await Wait.UntilAsync(() => main.Inbox.Rows.Length == 1 && main.Inbox.Rows[0].NeedsApproval);
        var row = main.Inbox.Rows[0];
        row.ToggleSnooze();
        row.ToggleSettled();
        await Assert.That(row.Muted).IsTrue();
        await Assert.That(row.State.Archived).IsTrue();
        main.Inbox.Agent = "Another provider";
        main.Inbox.Host = "Another computer";
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        main.Inbox.Reset();
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        await Assert.That(main.Inbox.Rows[0].NeedsApproval).IsTrue();
        main.Inbox.State = "Needs attention";
        await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "inbox-approval-light");
            await OpenViaKeyboardAsync(window);
            await Assert.That(main.Inbox.IsOpen).IsFalse();
            await Assert.That(main.Selected).IsEqualTo(thread);
            await Assert.That(thread.SelectedLane).IsEqualTo(thread.Main);
            thread.Questions.Accept();
            await Wait.UntilAsync(() => !thread.IsActive);
            await Assert.That(thread.Approvals).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Workspace mute is isolated and the pinned task stays first across filters.</summary>
    /// <returns>The cross-project assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AcrossProjects() => HeadlessApp.RunAsync(static async () =>
    {
        using var first = await TestRepository.CreateAsync();
        using var second = await TestRepository.CreateAsync();
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(new(folder.Path), node, themes);
        const string Alpha = "Web client";
        const string Beta = "Build service";
        main.Projects.Open(new(Guid.NewGuid(), Alpha, first.Remote, [new(node.Settings.Id, first.Root)]));
        await StartAsync(main);
        var initial = main.Selected!;
        main.Inbox.Show();
        main.Inbox.Rows[0].TogglePin();
        main.Inbox.Rows[0].ToggleMute();
        main.StartNew();
        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        main.Projects.Open(new(Guid.NewGuid(), Beta, second.Remote, [new(node.Settings.Id, second.Root)]));
        main.Composer.Prompt = "Check the build service";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false } && notifier.Notices.Count > 0);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            window.UpdateLayout();
            var action = window.FindDescendantOfType<SideView>()!.FindControl<Button>("ShowInbox")!;
            await Assert.That(action.Focus()).IsTrue();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(main.Inbox.IsOpen).IsTrue();
            await Assert.That(main.Inbox.Rows[0].Project).IsEqualTo(Alpha);
            main.Inbox.Project = Beta;
            await Assert.That(main.Inbox.Rows.Length).IsEqualTo(1);
            await Assert.That(main.Inbox.Rows[0].Muted).IsFalse();
            main.Inbox.Reset();
            main.Inbox.Rows[0].IsExpanded = true;
            main.Inbox.Refresh();
            await Pictures.SaveAsync(window, "inbox-projects");
            main.Inbox.Rows[0].Open();
            await Assert.That(main.Selected).IsEqualTo(initial);
            await Assert.That(main.Projects.Selected.Info.Id).IsEqualTo(initial.Project!.Id);
            await Wait.UntilAsync(() => Array.TrueForAll([.. main.Projects.Items], static project => !project.IsBusy));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks the exact snooze deadline and routine workspace notification suppression.</summary>
    /// <returns>The delivery and expiry checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WakeAndMute() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await StartAsync(main);
        var clock = new ManualTime();
        var inbox = new InboxViewModel(main, [], static () => { }, clock);
        inbox.Show();
        try
        {
            inbox.Rows[0].ToggleSnooze();
            await Assert.That(inbox.Rows).IsEmpty();
            clock.Advance(TimeSpan.FromHours(1));
            inbox.Refresh();
            await Assert.That(inbox.Rows.Length).IsEqualTo(1);
            await Assert.That(inbox.IsQuiet(main.Threads[0])).IsFalse();
        }
        finally
        {
            inbox.Close();
        }

        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        main.Inbox.Show();
        main.Inbox.Rows[0].ToggleMute();
        main.StartNew();
        main.Composer.Prompt = "Another task in this workspace";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: false });
        await Assert.That(notifier.Notices).IsEmpty();
        await Assert.That(notifier.Sounds).IsEmpty();
    });

    /// <summary>Invokes the rendered inbox row action using the keyboard.</summary>
    /// <param name="window">The running Master window.</param>
    /// <returns>The focus assertions.</returns>
    private static async Task OpenViaKeyboardAsync(MainWindow window)
    {
        window.UpdateLayout();
        var inbox = window.FindDescendantOfType<InboxView>()!;
        Button? action = null;
        foreach (var control in inbox.GetVisualDescendants())
        {
            if (control is not Button { Content: "Open task" } button)
            {
                continue;
            }

            action = button;
            break;
        }

        await Assert.That(action).IsNotNull();
        await Assert.That(action!.Focus()).IsTrue();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
    }

    /// <summary>Starts and completes a conversation.</summary>
    /// <param name="main">The master.</param>
    /// <returns>The completed conversation.</returns>
    private static async Task StartAsync(MainViewModel main)
    {
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = Prompt;
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Threads.Count == 1 && !main.Threads[0].IsActive);
    }

    /// <summary>Creates an isolated master connected to its local test host.</summary>
    /// <param name="store">The durable master state.</param>
    /// <param name="node">The host.</param>
    /// <param name="themes">The application theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, Host, node.Endpoint), AvaloniaScheduler.Instance);
}
