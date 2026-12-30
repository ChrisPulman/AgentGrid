// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests the desktop application with real hosts and fake agents.</summary>
[NotInParallel]
internal sealed class UiTests
{
    /// <summary>The name of the first host.</summary>
    private const string Studio = "Studio PC";

    /// <summary>The name of the second host.</summary>
    private const string Server = "Build server";

    /// <summary>The address of a machine for itself.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>An address no computer has.</summary>
    private const string FarAway = "192.0.2.1";

    /// <summary>The space between the parts of a small window.</summary>
    private const int Space = 16;

    /// <summary>The width and height of a small window.</summary>
    private const int SmallWindow = 780;

    /// <summary>A height that shows a whole settings page.</summary>
    private const int TallWindow = 1500;

    /// <summary>The first sub-task.</summary>
    private const string Api = """{"id":"api","title":"Write the endpoint","node":"n2","prompt":"Add GET /health to the service and return the build version."}""";

    /// <summary>The second sub-task.</summary>
    private const string Docs = """{"id":"docs","title":"Update the docs","after":["api"],"prompt":"# Health check\nDescribe it.\n```http\nGET /health\n```\nKeep it short."}""";

    /// <summary>The task the tests use.</summary>
    private const string Task = $"Add a health check to the service\n{FakeDriver.PlanMark}{{\"tasks\":[{Api},{Docs}]}}\n";

    /// <summary>A new Master goes straight to pairing and preserves the draft.</summary>
    /// <returns>The empty-state checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FirstRunSetup() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            main.Composer.Prompt = "Review search";
            await Pictures.SaveAsync(window, "setup-first-run");
            await Assert.That(window.SetUpLeader.IsEffectivelyVisible).IsTrue();
            window.SetUpLeader.Command!.Execute(null);
            window.UpdateLayout();
            await Assert.That(main.Settings.IsOpen).IsTrue();
            await Assert.That(((TabItem)window.Settings.Sections.SelectedItem!).Header as string).IsEqualTo("Computers");
            main.Settings.Close();
            await Assert.That(main.Composer.Prompt).IsEqualTo("Review search");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>After a handover only the new installation can receive a title request.</summary>
    /// <returns>The routing checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TitleAfterHandover() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.FindSetupReader() is not null);
        var replacement = main.FindSetupReader()!.ToProfile();
        var previous = replacement with { InstallationId = "previous" };
        var host = replacement.HostId;
        var summary = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, "Review the parser") { Route = LeaderRoute.From(previous) };
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues()) { Leader = previous };
        var pending = main.CreateTitleSuggestion(thread);
        thread.Apply(new(host, FeedKind.Activity, new(summary.RunId, 0), 0, null, new RunActivity("New orchestrator", "Handover")));
        await Assert.That(thread.TitleRoute).IsNull();
        _ = thread.Learn(summary with { Route = LeaderRoute.From(replacement) });
        await pending.GenerateAsync();
        await Assert.That(node.Driver.Requests.IsEmpty).IsTrue();
        node.Driver.Answers.Enqueue("Review parser");
        var model = main.CreateTitleSuggestion(thread);
        await model.GenerateAsync();
        await Assert.That(model.Output).IsEqualTo("Review parser");
        await Assert.That(node.Driver.Requests.ToArray()[0].InstallationId).IsEqualTo(replacement.InstallationId);
        await Assert.That(thread.Leader).IsNull();
    });

    /// <summary>Restores device routing on reconnect without carrying it to an unrelated turn.</summary>
    /// <returns>The device routing checks.</returns>
    [Test]
    internal async Task DeviceHistory()
    {
        var host = Guid.NewGuid();
        var device = new TaskDevice(host, "android:emulator-5554");
        var summary = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Queued, "Test") { Device = device };
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues());
        await Assert.That(thread.DeviceConstraint?.Device).IsEqualTo(device);
        thread.Restart(summary with { Device = null }, host);
        await Assert.That(thread.DeviceConstraint?.Device).IsEqualTo(device);
        thread.Begin(summary with { RunId = Guid.NewGuid(), Device = null }, host);
        await Assert.That(thread.DeviceConstraint).IsNull();
    }

    /// <summary>Verifies device requests are scoped to the active task.</summary>
    /// <returns>Task routing and draft preservation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DeviceTaskRoute() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.FindSetupReader() is not null);
        node.Driver.IsStuck = true;
        await using var picker = main.CreateTestDevices();
        const string emulator = "android:emulator-5554";
        await Assert.That(picker.ChooseDraft!(picker.Hosts[0], emulator)).IsTrue();
        await Assert.That(main.Composer.HasDevice).IsTrue();
        main.Composer.Prompt = FakeDriver.WaitPrompt;
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected is { IsActive: true } && !node.Driver.Requests.IsEmpty);
        var thread = main.Selected!;
        node.Driver.IsStuck = false;
        await Assert.That(main.Composer.HasDevice).IsFalse();
        await Assert.That(thread.DeviceChoice?.Id).IsEqualTo(emulator);
        await Assert.That(node.Driver.Requests.ToArray()[0].Device?.TargetId).IsEqualTo(emulator);
        const string draft = "Keep my draft";
        main.Composer.Prompt = draft;
        await using var devices = main.CreateTestDevices();
        await Assert.That(devices.HasTask).IsTrue();
        await Assert.That(devices.Constraint?.TargetId).IsEqualTo(emulator);
        await Assert.That(devices.MatchesSelection()).IsFalse();
        node.Driver.Answers.Enqueue("2");
        var response = await devices.Recommend!("Choose a device", CancellationToken.None);
        await Assert.That(response).IsEqualTo("2");
        var request = node.Driver.Requests.ToArray()[^1];
        await Assert.That(request.Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(request.SessionId).IsEmpty();
        var sent = await devices.ApplyDevice!(devices.Hosts[0], emulator);
        await Assert.That(sent).IsTrue();
        await Assert.That(thread.DeviceChoice?.Id).IsEqualTo(emulator);
        await Assert.That(main.Composer.Prompt).IsEqualTo(draft);
        main.Selected = null;
        await using var other = main.CreateTestDevices();
        await Assert.That(other.Previous).IsNull();
        await Assert.That(other.HasTask).IsFalse();
        await Assert.That(async () => await devices.Recommend!("Choose again", CancellationToken.None)).Throws<InvalidOperationException>();
    });

    /// <summary>The task tools menu opens from the keyboard and the title request reuses the task leader.</summary>
    /// <returns>The navigation and routing checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TaskToolsAndTitle() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.FindSetupReader() is not null);
            main.Panel.IsPinned = true;
            window.UpdateLayout();
            var button = window.Wide.TaskTools;
            _ = button.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            var menu = (MenuFlyout)button.Flyout!;
            await Assert.That(menu.IsOpen).IsTrue();
            var schedule = (MenuItem)menu.Items[^1]!;
            await Assert.That(schedule.Command).IsNotNull();
            menu.Hide();
            main.Composer.Prompt = "Review workspace search";
            await main.SendAsync();
            var thread = main.Threads[0];
            await Wait.UntilAsync(() => !thread.IsActive && !main.IsSending);
            var original = thread.Title;
            node.Driver.Answers.Enqueue("Search the workspace");
            var model = main.CreateTitleSuggestion(thread);
            var dialog = new TitleSuggestionWindow(model);
            dialog.Show(window);
            await Wait.UntilAsync(() => !model.Busy);
            await Assert.That(model.Output).IsEqualTo("Search the workspace");
            await Pictures.SaveAsync(dialog, "title-review");
            var request = node.Driver.Requests.ToArray()[^1];
            await Assert.That(request.InstallationId).IsEqualTo(thread.Leader!.InstallationId);
            await Assert.That(request.Permission).IsEqualTo(PermissionLevel.ReadOnly);
            await Assert.That(request.SessionId).IsEmpty();
            dialog.Close();
            await Assert.That(thread.Title).IsEqualTo(original);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Setup help is local until the user asks for a read-only explanation.</summary>
    /// <returns>The request and keyboard checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SetupAdvice() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.FindSetupReader() is not null);
            main.Settings.Open();
            await Wait.UntilAsync(() => window.Settings.DoneSettings.IsFocused);
            await Pictures.SaveAsync(window, "settings-connections");
            var help = window.Settings.SetupHelp;
            _ = help.Focus();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => help.Flyout!.IsOpen && window.Settings.Explain.IsVisible);
            await Assert.That(node.Driver.Requests.IsEmpty).IsTrue();
            var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Settings.Explain.PropertyChanged += (_, change) =>
            {
                if (change.Property == Button.IsEnabledProperty && change.NewValue is true)
                {
                    _ = answered.TrySetResult();
                }
            };
            window.Settings.Explain.RaiseEvent(new(Button.ClickEvent));
            await Wait.UntilAsync(() => answered.Task.IsCompleted);
            var request = node.Driver.Requests.ToArray()[0];
            await Assert.That(request.Permission).IsEqualTo(PermissionLevel.ReadOnly);
            await Assert.That(request.Prompt).Contains("Keyboard and accessibility");
            await Assert.That(request.Prompt.Contains(node.Endpoint.Token, StringComparison.Ordinal)).IsFalse();
            await Assert.That(request.TaskId).IsEqualTo(Guid.Empty);
            help.Flyout!.Hide();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The selected worker scopes Enter and the queue shortcut to immediate steering.</summary>
    /// <param name="shortcut">Whether to use the explicit queue shortcut.</param>
    /// <returns>The two-node check.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WorkerContextSteers(bool shortcut) => HeadlessApp.RunAsync(async () =>
    {
        await using var north = new TestNode(Studio);
        await using var south = new TestNode(Server);
        using var folder = new TestFolder();
        var remote = south.Endpoint;
        var host = new SavedHost(south.Settings.Id, Server, Loopback, south.Relay.Port, remote.Fingerprint, remote.Token);
        var settings = new MasterSettings { Hosts = [host], QueuesByDefault = true };
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), settings, themes, CreateLocal(north, north.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        try
        {
            window.Show();
            await Wait.UntilAsync(() => main.Settings.Nodes.Count == main.Hosts.Count && main.Settings.Nodes[0].IsReady && main.Settings.Nodes[1].IsReady);
            SetOrder(main);
            south.Driver.IsStuck = true;
            main.Composer.Prompt = Task;
            await main.SendAsync();
            var thread = main.Threads[0];
            await Wait.UntilAsync(() => thread.Lanes.Count > 1 && !south.Driver.Requests.IsEmpty);
            thread.SelectedLane = thread.Lanes[1];
            var composer = window.FindControl<ComposerView>("Composer")!;
            var queue = composer.FindControl<Button>("QueuePrompt")!;
            window.UpdateLayout();
            await Assert.That(queue.IsEffectivelyVisible).IsFalse();
            await Assert.That(composer.FindControl<Button>("SteerWorker")!.IsEffectivelyVisible).IsTrue();
            await Assert.That(thread.ContextLabel).Contains(Server);
            const string message = "Include the build date";
            _ = composer.FindControl<TextBox>("PromptBox")!.Focus();
            window.KeyTextInput(message);
            await Pictures.SaveAsync(window, $"worker-context-{shortcut}");
            var keys = shortcut ? RawInputModifiers.Control | RawInputModifiers.Shift : RawInputModifiers.None;
            window.KeyPress(Key.Enter, keys, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, keys, PhysicalKey.None, null);
            await Wait.UntilAsync(() => north.Driver.Requests.Count > 1 && !main.IsSending);
            var received = north.Driver.Requests.ToArray()[1].Prompt;
            await Assert.That(received).Contains($"[AgentGrid worker context · {thread.SelectedLane.Assignment}");
            await Assert.That(received).Contains(message);
            await Assert.That(thread.Queue.HasItems).IsFalse();
            await Assert.That(main.Composer.Prompt).IsEmpty();
            Click(composer.FindControl<Button>("ProjectContext")!);
            await Wait.UntilAsync(() => thread.SelectedLane == thread.Main);
            window.UpdateLayout();
            await Assert.That(queue.IsEffectivelyVisible).IsTrue();
            await Assert.That(main.QueuesByDefault).IsTrue();
            await CheckEndedWorkerAsync(main, thread);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The orchestrator is visible before delegation and stays selected as workers join.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OrchestratorIsVisibleBeforeDelegation() => HeadlessApp.RunAsync(static async () =>
    {
        var host = Guid.NewGuid();
        var summary = new RunSummary(Guid.NewGuid(), true, host, 0, RunPhase.Running, "Plan the work");
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues());
        var view = new ThreadView { DataContext = thread };
        var window = new Window { Content = view, Width = SmallWindow, Height = SmallWindow };
        try
        {
            window.Show();
            var cards = view.FindControl<ListBox>("TaskLanes")!;
            await Assert.That(cards.IsEffectivelyVisible).IsTrue();
            await Assert.That(cards.ItemCount).IsEqualTo(1);
            await Assert.That(cards.SelectedItem).IsSameReferenceAs(thread.Main);
            thread.Apply(new(host, FeedKind.Lane, new(summary.RunId, 1), 0, null, new LaneInfo("Build", "Worker", Server, "model", "Build project")));
            await Assert.That(thread.Lanes[1].Badge).IsEqualTo("#1");
            const int both = 2;
            await Assert.That(cards.ItemCount).IsEqualTo(both);
            await Assert.That(cards.SelectedItem).IsSameReferenceAs(thread.Main);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A task is planned, shared between two hosts and shown in both themes.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TaskIsSharedAndShown() => HeadlessApp.RunAsync(async () =>
    {
        await using var north = new TestNode(Studio);
        await using var south = new TestNode(Server);
        using var folder = new TestFolder();
        var store = new MasterStore(folder.Path);
        var remote = south.Endpoint;
        var settings = new MasterSettings { Hosts = [new(south.Settings.Id, Server, Loopback, south.Relay.Port, remote.Fingerprint, remote.Token)] };
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = CreateLocal(north, north.Endpoint);
        await using var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Settings.Nodes.Count == main.Hosts.Count && main.Settings.Nodes[0].IsReady && main.Settings.Nodes[1].IsReady);
        await Pictures.SaveAsync(window, "start-light");

        SetOrder(main);
        await Assert.That(main.Hosts[1].Nodes[0].Rank).IsEqualTo(main.Hosts.Count);
        main.Composer.Prompt = Task;
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => !thread.IsActive);

        await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(thread.Lanes.Count).IsEqualTo(main.Hosts.Count + 1);
        LaneViewModel[] lanes = [.. thread.Lanes];
        await Assert.That(main.Hosts[1].Nodes[0].ActivityLabel).IsEqualTo("n2");
        await Assert.That(Array.Exists(lanes, static lane => lane.Badge == "n2" && lane.Assignment.Contains("api", StringComparison.Ordinal))).IsTrue();
        await Assert.That(Array.Exists(lanes, static lane => lane.Place.Contains(Server, StringComparison.Ordinal))).IsTrue();
        await Assert.That(Array.Exists(lanes, static lane => lane.GetAnswer().Contains("GET /health", StringComparison.Ordinal))).IsTrue();
        await Pictures.SaveAsync(window, "task-light");

        var isDark = false;
        using var subscription = themes.IsDark.Subscribe(value => isDark = value);
        thread.SelectedLane = thread.Lanes[^1];
        main.Theme = ThemeChoice.Dark;
        await Assert.That(isDark).IsTrue();
        await Assert.That(window.ActualThemeVariant).IsEqualTo(ThemeVariant.Dark);
        await Pictures.SaveAsync(window, "task-dark");
        main.Selected = null;
        await Assert.That(main.Hosts[1].Nodes[0].ActivityLabel).IsEmpty();
        main.Selected = thread;
        await Assert.That(main.Hosts[1].Nodes[0].ActivityLabel).IsEqualTo("n2");
        await Assert.That(store.Load().Theme).IsEqualTo(ThemeChoice.Dark);
        await Assert.That(store.Load().Nodes.Length).IsEqualTo(main.Hosts.Count);
        window.Close();
    });

    /// <summary>A question of an agent on another host is shown and answered.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QuestionIsAnswered() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = CreateLocal(node, node.Endpoint);
        var settings = new MasterSettings { Hosts = [new(Guid.NewGuid(), Server, FarAway, 1, node.Endpoint.Fingerprint, node.Endpoint.Token)] };
        await using var main = new MainViewModel(new(folder.Path), settings, themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);

        // A code that ends up in the program that created it is not used up.
        main.Ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint).ToString();
        await main.PairAsync();
        await Assert.That(main.PairingMessage).Contains("belongs to this computer");
        await Assert.That(main.Hosts.Count).IsEqualTo(settings.Hosts.Length + 1);

        // The address of a machine for itself is not told to others, because it leads elsewhere there.
        await Assert.That(main.Hosts[0].DescribeFor(main.Hosts[1]).Addresses).IsEmpty();
        await Assert.That(main.Hosts[1].DescribeFor(main.Hosts[0]).Addresses).IsEquivalentTo([FarAway]);
        await Assert.That(main.Hosts[0].DescribeFor(main.Hosts[0]).Addresses).IsEquivalentTo([Loopback]);

        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Write a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        await Pictures.SaveAsync(window, "approval-dark");
        thread.Questions.Accept();
        await Wait.UntilAsync(() => !thread.IsActive);

        await Assert.That(thread.Lanes[1].GetAnswer()).IsEqualTo("allowed");
        await Assert.That(thread.Approvals).IsEmpty();
        window.Close();
    });

    /// <summary>The questions of an agent are one stack that is sent at once, and the commands of an agent are folded until the user opens them.</summary>
    /// <returns>The test task.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QuestionsAreStacked() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        const string Know = $"\"prompt\":\"{FakeDriver.KnowPrompt}\"";
        main.Composer.Prompt = $"Paint it.\n{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Paint the door\",{Know}}}]}}\n";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        thread.SelectedLane = thread.Lanes[1];
        thread.SelectedLane.Apply(new(thread.HostId, FeedKind.Activity, thread.SelectedLane.Key, 0, null, new RunActivity("Read", "Program.cs")));
        thread.SelectedLane.Apply(new(thread.HostId, FeedKind.Activity, thread.SelectedLane.Key, 0, null, new RunActivity("Bash", "dotnet build\ndotnet test")));
        await Pictures.SaveAsync(window, "questions-light");

        var steps = (StepsItem)thread.SelectedLane.Items[^1];
        await Assert.That(steps.Text).StartsWith("2 steps");
        steps.IsExpanded = true;
        main.Theme = ThemeChoice.Dark;
        for (var left = thread.Questions.Count; left > 0; left--)
        {
            await Assert.That(thread.Approvals.Count).IsEqualTo(1);
            var question = thread.Questions.Current!;
            if (question.Options.Length > 0)
            {
                question.Options[0].IsChosen = true;
            }
            else
            {
                question.Own = "Door";
                await Pictures.SaveAsync(window, "questions-dark");
            }

            thread.Questions.Accept();
        }

        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Lanes[1].GetAnswer()).IsEqualTo("Red;Small;Door");
        window.Close();
    });

    /// <summary>Questions that an orchestrator writes as text get cards, and the user can write to a task that waits.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WrittenQuestionsAreCards() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.Answers.Enqueue("**Questions for you:**\n\n1. **D2:** should the Arrow stream be in scope? I suggest yes, but optional.\n2. **D4:** is one database for each transaction enough?");
        main.Composer.Prompt = "Plan it";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Questions.Count == 1 + 1);
        await Assert.That(thread.Questions.Current!.Options[0].Label).IsEqualTo("As recommended");
        await Pictures.SaveAsync(window, "written-questions-light");
        thread.Questions.Current.Options[0].IsChosen = true;
        thread.Questions.Accept();
        await Pictures.SaveAsync(window, "written-questions-next-light");

        const string Message = "Document it as a limit";
        node.Driver.Answers.Enqueue("""
            ## What **changed**

            The *limit* is in `docs/limits.md`, see [the guide](https://example.com/guide). ~~Old text~~

            - **D2:** the Arrow stream is optional, and this entry is long enough that it needs a second line, which starts below the first one and not below the bullet
              1. first step
              2. second step
            - [x] checked

            | Part | Tests | State |
            |:-----|------:|:-----:|
            | `core` | 120 | **done** |
            | shell | 7 | later |

            > A transaction writes to one database.

            ---
            Understood.
            """);
        main.Composer.Prompt = Message;
        await main.SendAsync();
        await Assert.That(main.Error).IsEmpty();
        await Assert.That(main.Composer.Prompt).IsEmpty();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Questions.HasQuestions).IsFalse();
        TranscriptItem[] items = [.. thread.Main.Items];
        await Assert.That(Array.Exists(items, static item => item.IsRequest && item.Text.EndsWith(Message, StringComparison.Ordinal))).IsTrue();
        RunRequest[] turns = [.. node.Driver.Requests];
        await Assert.That(turns[^1].Prompt).Contains(Message);
        await Assert.That(turns[^1].Prompt).Contains("My answer: As recommended");
        await Pictures.SaveAsync(window, "written-questions-done-light");
        window.Close();
    });

    /// <summary>Local tasks wait for memory, resume automatically and still report an exhausted account.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BusyComputerStaysInTheGrid() => HeadlessApp.RunAsync(async () =>
    {
        const int available = 16;
        var sampler = new FakeSampler(0);
        await using var node = new TestNode(sampler, Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Hosts[0].IsStrained);
        var (host, agent) = (main.Hosts[0], main.Orchestrators[0]);
        await Assert.That(host.Summary).Contains("Tasks wait for capacity");

        main.Composer.Prompt = "wait for memory";
        await main.SendAsync();
        await Wait.UntilAsync(() => host.IsBusy && main.Threads[0].Main.Phase == RunPhase.Queued);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
        await Assert.That(host.Summary).Contains("1 waiting");
        await Pictures.SaveAsync(window, "parallel-waiting");
        sampler.FreeGigabytes = available;
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);
        await Assert.That(main.Threads[0].Main.Phase).IsEqualTo(RunPhase.Completed);

        (node.Driver.Failure, node.Driver.Account) = (RunFailure.UsageLimit, AccountState.NoCredits);
        main.StartNew();
        main.Composer.Prompt = "and once more";
        await main.SendAsync();
        await Wait.UntilAsync(() => agent.IsUsedUp);
        await Assert.That(agent.Summary).IsEqualTo("Out of credits");
        await Pictures.SaveAsync(window, "busy-light");
        main.Settings.Show(agent);
        await Pictures.SaveAsync(window, "used-up-light");
        node.Driver.Failure = RunFailure.None;
        await Assert.That(agent.ToString()).Contains("Out of credits");
        agent.UseAgain();
        await Wait.UntilAsync(() => agent.IsReady);
        window.Close();
    });

    /// <summary>A task goes on after its host was restarted, and the app shows all of it although the host counts from one again.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RestartedHostIsFollowed() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = CreateLocal(node, node.Endpoint with { Port = node.Relay.Port });
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.IsStuck = true;
        main.Composer.Prompt = "the same words";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Session.Length > 0);

        node.Driver.IsStuck = false;
        await node.RestartAsync();
        await Wait.UntilAsync(() => !thread.IsActive);

        await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(thread.Main.GetAnswer()).Contains("the same words");
        await Assert.That(main.Threads.Count).IsEqualTo(1);
        await Assert.That(thread.Main.Items[0].IsPrompt).IsTrue();
        await Assert.That(thread.Main.Items[1].IsPrompt).IsFalse();
    });

    /// <summary>Rejects stale drafts, then freezes the reviewed lines for the host queue.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QueueKeepsReviewedLines() => HeadlessApp.RunAsync(static async () =>
    {
        const string file = "review.txt";
        const string text = "outside\r\nselected text\r\nprivate line";
        const int line = 2;
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, new(), themes, CreateLocal(node, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await OpenAsync(main, repository);
        repository.Write(file, text);
        var source = ProjectReference.Create(main.Projects.Selected.Place!, file, text, line, line);
        main.Composer.References.Add(source);
        repository.Write(file, "changed");
        await main.SendAsync();
        await Assert.That(main.Error).Contains("changed");
        await Assert.That(main.Composer.HasDraft).IsTrue();
        await Assert.That(node.Driver.Requests).IsEmpty();
        main.Composer.Clear();
        node.Driver.IsStuck = true;
        main.Composer.Prompt = "Start a review";
        await main.SendAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1);
        repository.Write(file, text);
        main.Composer.References.Add(source);
        await main.QueueAsync();
        await Assert.That(main.Composer.HasDraft).IsFalse();
        repository.Write(file, "changed again");
        var queued = store.Load().Queue;
        await Assert.That(queued).HasSingleItem();
        await Assert.That(queued[0].Prompt).IsEqualTo("[Source: review.txt#L2-L2]\nselected text\n[End of source]");
        main.Stop();
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);
    });

    /// <summary>A project is opened, compared, committed and merged, and the grid gets its conflicts.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectIsManaged() => HeadlessApp.RunAsync(async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode(Studio);
        node.Driver.Skills.Add(new("painting", "Paints a picture"));
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var local = CreateLocal(node, node.Endpoint);
        await using var main = new MainViewModel(store, new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);

        await OpenAsync(main, repository);
        var project = main.Projects.Selected;
        await Assert.That(project.Branch).IsEqualTo("main");
        await Assert.That(store.Load().Projects).HasSingleItem();

        // Compare and commit.
        repository.Write(TestRepository.FileName, "one\n2\nthree\n");
        repository.Write("notes.md", "# Notes\n");
        await project.RefreshAsync();
        project.Change = project.Changes[0];
        await Wait.UntilAsync(() => project.Comparison.Length > 0);
        await Assert.That(project.Comparison).Contains(static line => line.IsAdded && line.Text == "+2");
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 1;
        project.Message = "Use digits";
        await Pictures.SaveAsync(window, "project-light");
        project.Changes[^1].IsChosen = false;
        await project.CommitAsync();
        await Assert.That(project.Problem).IsEmpty();
        await Assert.That(project.Changes).HasSingleItem();
        await Assert.That(project.PushText).IsEqualTo("Push 1");

        // Merge with a conflict and give it to the grid.
        _ = await repository.CreateConflictAsync();
        await project.RefreshAsync();
        await Assert.That(project.IsMerging && project.HasConflicts).IsTrue();
        foreach (var change in project.Changes)
        {
            project.Change = change.HasConflict ? change : project.Change;
        }

        await Wait.UntilAsync(() => project.Comparison.Length > 0);
        main.Theme = ThemeChoice.Dark;
        await Pictures.SaveAsync(window, "conflict-dark");
        project.SolveWithGrid();
        await Wait.UntilAsync(() => main.Threads is [{ IsActive: false }]);
        await Assert.That(node.Driver.Requests.ToArray()[0].WorkingDirectory).IsEqualTo(repository.Root);
        await Assert.That(node.Driver.Requests.ToArray()[0].Prompt).Contains(TestRepository.FileName);
        await project.TakeTheirsAsync(project.Changes[0]);
        await project.FinishMergeAsync();
        await Assert.That(project.Problem).IsEmpty();
        await Assert.That(project.IsMerging).IsFalse();
        window.Close();
    });

    /// <summary>Text, images and files from the clipboard become part of the prompt and reach the agent.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClipboardIsPasted() => HeadlessApp.RunAsync(async () =>
    {
        const string Words = "look at this";
        const int LongLength = 9000;
        await using var node = new TestNode(Studio);
        node.Driver.Skills.Add(new("painting", "Paints a picture"));
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var local = CreateLocal(node, node.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var composer = window.FindControl<ComposerView>("Composer")!;
        using var picture = window.CaptureRenderedFrame();
        var clipboard = window.Clipboard!;
        await clipboard.SetTextAsync(Words);
        await composer.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo(Words);
        await clipboard.SetTextAsync(new('x', LongLength));
        await composer.PasteAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo(Words);
        await clipboard.SetBitmapAsync(picture!);
        await composer.PasteAsync();
        await Assert.That(Array.ConvertAll([.. main.Composer.Attachments], static file => file.MediaType)).IsEquivalentTo(["application/octet-stream", "image/png"]);
        main.ShowTools();
        main.Composer.Tools[0].IsPicked = true;
        await Pictures.SaveAsync(window, "prompt-dark");
        await main.SendAsync();
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty && !main.IsSending && main.Threads is [{ IsActive: false }]);
        var requests = node.Driver.Requests.ToArray();
        await Assert.That(requests).HasSingleItem();
        var request = requests[0];
        await Assert.That(request.Files.Length).IsEqualTo(request.Attachments.Length);
        await Assert.That(request.Prompt).Contains(Words).And.Contains("- painting: me");
        await Assert.That(main.Composer.HasAttachments).IsFalse();
        await Assert.That(Directory.GetFiles(Path.Combine(folder.Path, "pasted"))).IsEmpty();
        window.Close();
    });

    /// <summary>Everything that can be configured is in the settings, and the theme is chosen with three buttons.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SettingsHoldTheConfiguration() => HeadlessApp.RunAsync(async () =>
    {
        await using var north = new TestNode(Studio);
        await using var south = new TestNode(Server);
        using var folder = new TestFolder();
        var remote = south.Endpoint;
        var saved = new MasterSettings { Hosts = [new(south.Settings.Id, Server, Loopback, remote.Port, remote.Fingerprint, remote.Token)] };
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = CreateLocal(north, north.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), saved, themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var settings = main.Settings;
        await Wait.UntilAsync(() => settings.Nodes.Count == main.Hosts.Count && settings.Nodes[0].IsReady && settings.Nodes[1].IsReady);
        await Pictures.SaveAsync(window, "start-light");

        // A node of the grid opens its settings.
        settings.Show(settings.Nodes[1]);
        await Wait.UntilAsync(() => settings.Node!.Folders!.Default == south.Folder);
        await Pictures.SaveAsync(window, "settings-node-light");
        SetOrder(main);
        main.MoveUp(settings.Nodes[1]);
        await Assert.That(settings.Nodes[1].IsFirst).IsTrue();
        settings.Page = 1;
        await Pictures.SaveAsync(window, "settings-orchestrators-light");
        settings.ShowHosts();
        await Pictures.SaveAsync(window, "settings-computers-light");
        await ConnectAsync(window, settings.Connect, north);

        // The owner's settings of this computer are saved in its own file, and the node uses them at once.
        await ConfigureAsync(settings, north);
        await Wait.UntilAsync(() => main.Hosts[0].MaxAgents == 1);
        settings.Page++;
        settings.Page++;
        main.ThemeIndex = (int)ThemeChoice.Dark;
        await Pictures.SaveAsync(window, "settings-local-dark");
        await Assert.That(window.ActualThemeVariant).IsEqualTo(ThemeVariant.Dark);
        settings.Agents!.Kind = AgentKind.Other;
        await settings.Agents.Registry.OpenAsync();
        settings.Agents.Registry.Search = "agent";
        await Assert.That(settings.Agents.Registry.Items).HasSingleItem();
        settings.Agents.Registry.Search = string.Empty;
        window.Height = TallWindow;
        await Pictures.SaveAsync(window, "settings-registry-dark");
        settings.Close();
        await Pictures.SaveAsync(window, "start-dark");
        window.Close();
    });

    /// <summary>The folder of a node comes from the setup of its computer until the user chooses another one there, with the mouse or the keyboard.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FolderIsChosen() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var inner = Directory.CreateDirectory(Path.Combine(node.Folder, "first", "second")).FullName;
        var folders = new NodeFolderViewModel(master.Link);
        await folders.LoadAsync();
        await Assert.That(folders.Hint).StartsWith(node.Folder);

        var saved = 0;
        var model = new NodeViewModel(node.Settings.Id, master.Catalog[0], null, () => saved++) { Folders = folders };
        var view = new NodeSettingsView { DataContext = model };
        var window = new Window { Width = SmallWindow, Height = SmallWindow, Content = view };
        window.Show();
        Click(view.FindControl<Button>("FolderButton")!);
        await Wait.UntilAsync(() => folders.Folder == node.Folder && !folders.IsBusy);

        // The arrow keys only choose, and Enter opens.
        var panel = (StackPanel)((Flyout)view.FindControl<Button>("FolderButton")!.Flyout!).Content!;
        var list = panel.Children[1].FindControl<ListBox>("List")!;
        list.SelectedItem = Array.Find(folders.Entries, static entry => entry.Name == "first");
        await Assert.That(folders.Folder).IsEqualTo(node.Folder);
        window.UpdateLayout();

        // Only an active window passes keys on to the control that has the focus.
        window.Activate();
        Dispatcher.UIThread.RunJobs();
        _ = list.ContainerFromItem(list.SelectedItem!)!.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.UntilAsync(() => folders.Folder == Path.GetDirectoryName(inner) && !folders.IsBusy);
        await folders.EnterAsync(Array.Find(folders.Entries, static entry => entry.Name == "second")!);
        await Pictures.SaveAsync(window, "folder");
        Click(view.FindControl<Button>("UseFolderButton")!);
        await Assert.That(model.WorkingDirectory).IsEqualTo(inner);
        await Assert.That(saved).IsEqualTo(1);

        // The user goes elsewhere before the first answer, and stays there.
        var late = model.BrowseAsync();
        folders.Folder = node.Folder;
        await folders.GoAsync();
        await late;
        await Assert.That(folders.Folder).IsEqualTo(node.Folder);

        // A folder that is gone is said, and the user starts at the one from the setup.
        Directory.Delete(inner);
        await model.BrowseAsync();
        await Assert.That(folders.Folder).IsEqualTo(node.Folder);
        await Assert.That(folders.Message).IsNotEmpty();
        model.ResetFolder();
        await Assert.That(model.HasFolder).IsFalse();
        window.Close();
    });

    /// <summary>The user sees that the firewall is in the way and can open it, and sees an agent while it is installed.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WhatHappensIsShown() => HeadlessApp.RunAsync(static async () =>
    {
        // No node runs in this folder, so nothing listens on the address.
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(new() { DefaultFolder = folder.Path, Address = NodeSettings.AnyAddress });
        var access = new AccessViewModel(new FakeAccess { Status = FirewallStatus.Closed(new NodeSettings().Port, isPublic: true) }, folder.Path, isEmbedded: true);
        await access.CheckAsync();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var missing = new MissingAgentsViewModel(master.Link);
        await missing.ToggleAsync();
        missing.Items[0].ShowProgress(TimeSpan.FromMinutes(1));
        missing.Items[1].ShowWaiting();
        missing.Items[^1].ShowResult(isInstalled: true, "It is installed. Sign in to it once on that computer: open a terminal and run: agent login");
        var panel = new StackPanel { Margin = new(Space), Spacing = Space };
        panel.Children.Add(new AccessView { DataContext = access });
        panel.Children.Add(new MissingAgentsView { DataContext = missing });
        var window = new Window { Width = SmallWindow, Height = SmallWindow, Content = panel };
        window.Show();
        await Pictures.SaveAsync(window, "notices");
        await Assert.That(missing.Items[1].State).IsEqualTo("Waiting");
        await Assert.That(missing.Items[^1].State).IsEqualTo("Installed");
        await access.OpenAsync();
        await Assert.That(access.IsBlocked).IsFalse();
        window.Close();
    });

    /// <summary>Ending the task must not silently start a project turn with a worker draft.</summary>
    /// <param name="main">Master hosting the prompt.</param>
    /// <param name="thread">Conversation currently running.</param>
    /// <returns>The stale destination checks.</returns>
    private static async Task CheckEndedWorkerAsync(MainViewModel main, ThreadViewModel thread)
    {
        thread.SelectedLane = thread.Lanes[1];
        const string draft = "Keep this note for the worker";
        main.Composer.Prompt = draft;
        main.Stop();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.HasWorkerContext).IsTrue();
        await Assert.That(thread.CanSteerWorker).IsFalse();
        await main.SubmitAsync();
        await Assert.That(main.Composer.Prompt).IsEqualTo(draft);
        await Assert.That(thread.Queue.HasItems).IsFalse();
        await Assert.That(main.Error).Contains("no longer active");
    }

    /// <summary>Describes this computer without anything that would change it.</summary>
    /// <param name="node">Its node.</param>
    /// <param name="endpoint">How to reach the node.</param>
    /// <returns>This computer.</returns>
    private static LocalNode CreateLocal(TestNode node, NodeEndpoint endpoint) => new(null, node.Folder, node.Settings.Id, Studio, endpoint)
    {
        LoadRegistry = RegistrySample.LoadAsync,
        Startup = new FakeStartup(),
        Tailnet = new FakeTailnet(),
        Access = new FakeAccess(),
    };

    /// <summary>Clicks a button the way a screen reader does, with everything that a click of the mouse does.</summary>
    /// <param name="button">The button.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Click(Button button) => new ButtonAutomationPeer(button).Invoke();

    /// <summary>Goes through the steps that connect two computers.</summary>
    /// <param name="window">The window.</param>
    /// <param name="steps">The steps.</param>
    /// <param name="node">This computer.</param>
    /// <returns>A task that ends after the last step.</returns>
    private static async Task ConnectAsync(MainWindow window, ConnectViewModel steps, TestNode node)
    {
        steps.Open();
        await Pictures.SaveAsync(window, "connect-role-light");
        steps.IsHelper = true;
        await steps.NextAsync();
        await Pictures.SaveAsync(window, "connect-network-light");
        await steps.NextAsync();
        await steps.Network.InstallAsync();
        await Pictures.SaveAsync(window, "connect-tailscale-light");
        await steps.Network.SignInAsync();

        // This is another way to write the address of this machine for itself, so the test never opens a port to the network.
        node.Store.SaveSettings(node.Settings with { Address = "127.1" });
        await steps.NextAsync();
        await Assert.That(node.Store.LoadSettings().IsPrivate).IsTrue();
        node.Store.SaveSettings(node.Settings);
        await Pictures.SaveAsync(window, "connect-code-light");
        steps.Close();
    }

    /// <summary>Makes every node an orchestrator in the order of the hosts. Before that, the node that was ready first leads.</summary>
    /// <param name="main">The master.</param>
    private static void SetOrder(MainViewModel main)
    {
        foreach (var node in main.Settings.Nodes)
        {
            if (node.IsOrchestrator)
            {
                main.ToggleOrchestrator(node);
            }
        }

        foreach (var node in main.Settings.Nodes)
        {
            if (!node.IsOrchestrator)
            {
                main.ToggleOrchestrator(node);
            }
        }

        main.MoveUp(main.Settings.Nodes[0]);
    }

    /// <summary>Changes the settings of this computer.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="node">This computer.</param>
    /// <returns>A task that ends when they are saved.</returns>
    private static async Task ConfigureAsync(SettingsViewModel settings, TestNode node)
    {
        const string Second = "Second account";
        var (local, agents, masters) = (settings.Local!, settings.Agents!, settings.Masters!);
        local.Folder = "missing folder";
        local.Save();
        await Assert.That(local.Message).Contains("does not exist");
        local.Folder = node.Folder;
        local.MaxAgents = 1;

        // The test never opens a port to the network.
        await Assert.That(local.IsShared).IsFalse();
        local.Save();
        await Assert.That(node.Store.LoadSettings().Limits.MaxAgents).IsEqualTo(1);
        await Assert.That(node.Store.LoadSettings().IsShared).IsFalse();
        (agents.Name, agents.Program, agents.Home) = (Second, Environment.ProcessPath, node.Folder);
        agents.Add();
        await Assert.That(agents.Message).IsEmpty();
        var added = agents.Items[^1];
        await Assert.That(added.Name).IsEqualTo(Second);
        added.IsEnabled = false;
        await Assert.That(node.Store.LoadSettings().DisabledAgents).HasSingleItem();
        added.Remove();
        await Assert.That(node.Store.LoadSettings().Agents).HasSingleItem();
        await masters.CreateCodeAsync();
        await Assert.That(masters.Code).StartsWith("agentgrid://");
    }

    /// <summary>Finds the folder of a project and opens it.</summary>
    /// <param name="main">The master.</param>
    /// <param name="repository">The project.</param>
    /// <returns>A task that ends when it is open.</returns>
    private static async Task OpenAsync(MainViewModel main, TestRepository repository)
    {
        var finder = main.Projects.Finder;
        finder.Open();
        await Wait.UntilAsync(() => finder.Entries.Length > 0);
        finder.Folder = Path.GetDirectoryName(repository.Root)!;
        await finder.GoAsync();
        await Assert.That(finder.Entries).Contains(static entry => entry.IsRepository);
        finder.Folder = repository.Root;
        await finder.UseFolderAsync();
        await Wait.UntilAsync(() => main.Projects.Selected.IsRepository);
    }
}
