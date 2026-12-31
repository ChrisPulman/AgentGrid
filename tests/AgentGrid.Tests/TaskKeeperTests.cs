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
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests names, deletion and removal of tasks and projects, and the panel that shows them.</summary>
[NotInParallel]
internal sealed class TaskKeeperTests
{
    /// <summary>A prompt.</summary>
    private const string First = "first";

    /// <summary>Another prompt.</summary>
    private const string Second = "second";

    /// <summary>A third one.</summary>
    private const string Third = "third";

    /// <summary>The prompt of a scheduled task.</summary>
    private const string Planned = "planned";

    /// <summary>A name that the user gives.</summary>
    private const string Name = "Release work";

    /// <summary>Three agents in the order of the user.</summary>
    private const string InOrder = "first second third";

    /// <summary>The project.</summary>
    private const string Shop = "shop";

    /// <summary>The smallest width of the open panel.</summary>
    private const int WideWidth = 200;

    /// <summary>A name stays with its conversation, also after the next request and a new start of the program.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NameStays() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using (var main = CreateMain(store, node, themes))
        {
            var window = new MainWindow { DataContext = main };
            window.Show();
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
            var thread = await StartAsync(main, First);
            window.UpdateLayout();
            var preferences = new DesktopPreferences();
            preferences.Bindings[nameof(ShortcutCommand.TogglePanel)] = "F2";
            await Assert.That(main.SavePreferences(preferences)).IsTrue();
            var pinned = main.Panel.IsPinned;
            _ = FindRow(window, thread).Focus();
            window.KeyPress(Key.F2, RawInputModifiers.Shift, PhysicalKey.None, null);
            window.KeyRelease(Key.F2, RawInputModifiers.Shift, PhysicalKey.None, null);
            await Assert.That(thread.IsRenaming).IsFalse();
            window.KeyPress(Key.F2, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(main.Panel.IsPinned).IsEqualTo(pinned);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            await Assert.That(window.FocusManager?.GetFocusedElement()).IsTypeOf<TextBox>();
            window.KeyTextInput(Name);
            await Pictures.SaveAsync(window, "rename-light");
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That((thread.Title, thread.IsRenaming)).IsEqualTo((Name, false));

            thread.BeginRename();
            thread.Draft = "not this one";
            main.Tasks.EndRename(thread, isKept: false);
            await Assert.That(thread.Title).IsEqualTo(Name);

            main.Composer.Prompt = Second;
            await main.SendAsync();
            await Wait.UntilAsync(() => !thread.IsActive && thread.TaskIds.Count > 1);
            await Assert.That(main.Threads).HasSingleItem();
            await Assert.That(store.Load().Titles).IsEquivalentTo([new TaskTitle(thread.TaskId, Name)]);
            window.Close();
        }

        await using var next = CreateMain(store, node, themes);
        await Assert.That(next.Threads).HasSingleItem();
        var named = next.Threads[0];
        await Assert.That(named.Title).IsEqualTo(Name);
        await Assert.That(named.TaskIds.Count).IsGreaterThan(1);
        await Assert.That(named.IsActive).IsFalse();

        // Without a name, the first line of the request is back.
        named.BeginRename();
        named.Draft = "  ";
        next.Tasks.EndRename(named, isKept: true);
        await Assert.That(named.Title).IsEqualTo(Second);
        await Assert.That(store.Load().Titles).IsEmpty();
    });

    /// <summary>Only a task that has ended and that no scheduled task needs can be deleted. Its host forgets it as well.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EndedTaskIsDeleted() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using (var main = CreateMain(store, node, themes))
        {
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
            var kept = await StartAsync(main, First);
            node.Driver.IsStuck = true;
            main.Ask(Second);
            await Wait.UntilAsync(() => main.Threads.Count > 1);
            var thread = main.Threads[0];
            main.Tasks.Owner.Delete(thread);
            await Assert.That((main.Confirm.IsOpen, main.Confirm.Action)).IsEqualTo((true, string.Empty));
            await Assert.That(main.Confirm.Text).Contains("Stop it first");
            main.Confirm.Accept();
            await Assert.That(main.Threads.Count).IsEqualTo(1 + 1);
            main.Confirm.Cancel();
            main.Stop();
            await Wait.UntilAsync(() => !thread.IsActive);
            node.Driver.IsStuck = false;

            main.Tasks.Owner.Delete(thread);
            var window = new MainWindow { DataContext = main };
            window.Show();
            await Pictures.SaveAsync(window, "delete-dark");
            window.Close();
            main.Confirm.Cancel();
            await Assert.That(main.Threads.Count).IsEqualTo(1 + 1);
            main.Tasks.Owner.Delete(thread);
            main.Confirm.Accept();
            await Assert.That(main.Threads).HasSingleItem();
            await Assert.That(main.Selected).IsNull();
            await Assert.That(TaskRecords.IsDeleted(store.Load(), thread.TaskId)).IsTrue();

            var task = new ScheduledTask(Guid.NewGuid(), Planned, ScheduleRepeat.Once, DateTime.MaxValue);
            main.Schedule.Items.Add(new(task, string.Empty, static (_, _) => { }));
            await Assert.That(main.Run(task)).IsEmpty();
            await Wait.UntilAsync(() => main.Threads.Count > 1 && !main.Threads[0].IsActive);
            var planned = main.Threads[0];
            await Assert.That(main.Tasks.Owner.DescribeDuty(planned)).Contains(Planned);
            main.Schedule.Remove(main.Schedule.Items[0]);
            await Assert.That(main.Tasks.Owner.DescribeDuty(planned)).IsEmpty();
            await Assert.That(main.Tasks.Owner.DescribeDuty(kept)).IsEmpty();
        }

        // The host has forgotten it, and only that one.
        await using var next = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => next.Threads.Count > 1);
        await Task.Delay(TimeSpan.FromSeconds(1));
        await Assert.That(next.Threads.Count).IsEqualTo(1 + 1);
        await Assert.That(Array.Exists([.. next.Threads], static thread => thread.Title == Second)).IsFalse();
    });

    /// <summary>A project goes with its tasks and scheduled tasks, but not while one of them works.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectIsRemoved() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(Path.Combine(folder.Path, "master"));
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var loose = await StartAsync(main, First);
        var place = Directory.CreateDirectory(Path.Combine(folder.Path, Shop)).FullName;
        main.Projects.Finder.Open();
        main.Projects.Finder.Folder = place;
        await main.Projects.Finder.UseFolderAsync();
        var project = main.Projects.Selected.Info;
        _ = await StartAsync(main, Second);
        var task = new ScheduledTask(Guid.NewGuid(), Planned, ScheduleRepeat.Daily, DateTime.MaxValue) { ProjectId = project.Id };
        main.Schedule.Items.Add(new(task, Shop, static (_, _) => { }));
        node.Driver.IsStuck = true;
        main.Ask(Third);
        await Wait.UntilAsync(() => main.Threads[0].IsActive && main.Threads.Count > 1 + 1);
        main.Tasks.RemoveProject();
        await Assert.That(main.Confirm.Text).IsEqualTo("1 task of this project is still working. Stop it or wait for the end.");
        main.Confirm.Cancel();
        main.Stop();
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);

        main.Tasks.RemoveProject();
        await Assert.That(main.Confirm.Text).Contains("Its 2 tasks will be deleted, and its 1 scheduled task will be removed as well");
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Pictures.SaveAsync(window, "remove-project-light");
        window.Close();
        main.Confirm.Accept();
        await Assert.That(main.Threads).IsEquivalentTo([loose]);
        await Assert.That(main.Schedule.Items).IsEmpty();
        await Assert.That(main.Projects.Selected.IsNone).IsTrue();
        await Assert.That(main.Projects.FindSame(project)).IsNull();
        await Assert.That(Directory.Exists(place)).IsTrue();
        await Assert.That(store.Load().Projects).IsEmpty();
    });

    /// <summary>The panel folds into a bar with symbols, opens over the task, and remembers the pin.</summary>
    /// <param name="choice">The theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PanelFolds(ThemeChoice choice) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, choice);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Theme = choice });
        await using var main = CreateMain(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await Assert.That(window.ActualThemeVariant).IsEqualTo(choice == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
        var thread = await StartAsync(main, First);
        node.Driver.IsStuck = true;
        main.Ask(Second);
        await Wait.UntilAsync(() => main.Threads.Count > 1);
        var side = window.FindControl<SplitView>("Side")!;
        var rail = window.FindControl<RailView>("Rail")!;
        var wide = window.FindControl<SideView>("Wide")!;
        await Assert.That((wide.IsVisible, rail.IsVisible, side.DisplayMode)).IsEqualTo((true, false, SplitViewDisplayMode.CompactInline));
        await Assert.That(wide.Bounds.Width).IsGreaterThan(WideWidth);
        await Pictures.SaveAsync(window, $"panel-open-{choice}");

        main.Panel.IsPinned = false;
        await Assert.That((rail.IsVisible, wide.IsVisible)).IsEqualTo((true, false));
        await Assert.That(store.Load().IsPanelPinned).IsFalse();
        await Pictures.SaveAsync(window, $"panel-folded-{choice}");
        var icons = 0;
        foreach (var item in rail.GetVisualDescendants())
        {
            icons += item is StateIcon { Data: not null, Bounds.Width: > 0 } ? 1 : 0;
        }

        await Assert.That(icons).IsEqualTo(main.Threads.Count);
        var row = FindRow(window, thread);
        ClickCenter(window, row);
        await Assert.That(main.Selected).IsEqualTo(thread);

        main.Panel.Open();
        await Assert.That((wide.IsVisible, side.DisplayMode)).IsEqualTo((true, SplitViewDisplayMode.CompactOverlay));
        ClickCenter(window, window.Composer.PromptBox);
        await Assert.That(side.IsPaneOpen).IsFalse();
        await Assert.That(main.Panel.IsOpen).IsFalse();
        await Assert.That((rail.IsVisible, wide.IsVisible)).IsEqualTo((true, false));

        await Pictures.SaveAsync(window, $"panel-dismissed-{choice}");
        ClickCenter(window, rail.ShowPanel);
        await Assert.That((side.IsPaneOpen, wide.IsVisible, rail.IsVisible)).IsEqualTo((true, true, false));
        main.Open(main.Threads[0]);
        await Assert.That(rail.IsVisible).IsTrue();
        window.KeyPress(Key.OemComma, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.Comma, null);
        await Assert.That(main.Settings.IsOpen).IsTrue();
        window.Close();
    });

    /// <summary>A computer keeps its orchestrator until that one has no usage left.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OrchestratorStays() => HeadlessApp.RunAsync(static async () =>
    {
        var (host, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (first, second, third) = (CreateNode(host, First), CreateNode(host, Second), CreateNode(other, Third));
        var line = new OrchestratorLine([first, second, third]);
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(new(folder.Path), node, themes);
        var none = main.Projects.Selected;
        await Assert.That(Describe(line.List(none))).IsEqualTo(InOrder);

        first.HasAvailability = true;
        var later = TimeProvider.System.GetLocalNow().AddHours(1);
        first.AvailabilityFrom = later.TimeOfDay;
        first.AvailabilityTo = later.AddHours(1).TimeOfDay;
        await Assert.That(line.List(none)[0].InstallationId).IsEqualTo(Second);
        first.HasAvailability = false;

        // An agent that is away for another reason does not hand over to its neighbour.
        first.Update(first.Agent with { Problem = AgentInstallation.Checking });
        await Assert.That(line.List(none)[0].InstallationId).IsEqualTo(Third);
        await Assert.That(line.DescribeAbsence(none)).Contains("first on ");
        first.Update(first.Agent with { Problem = string.Empty, LimitedUntil = DateTimeOffset.MaxValue.AddDays(-1) });
        await Assert.That(Describe(line.List(none))).IsEqualTo("second third first");

        // The one that took over goes on, also when the first one has usage again.
        var thread = new ThreadViewModel(new(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 0, RunPhase.Completed, First), host, static (_, _) => { }, new NoQueues()) { Leader = second.ToProfile() };
        first.Update(first.Agent with { LimitedUntil = default });
        await Assert.That(Describe(line.Keep(line.List(none), thread))).IsEqualTo("second first third");
        await Assert.That(Describe(line.Keep(line.List(none), null))).IsEqualTo(InOrder);
        second.Update(second.Agent with { LimitedUntil = DateTimeOffset.MaxValue.AddDays(-1) });
        await Assert.That(line.Keep(line.List(none), thread)[0].InstallationId).IsEqualTo(First);
    });

    /// <summary>Clicks a control through the window so overlay dismissal participates in hit testing.</summary>
    /// <param name="window">Host window.</param>
    /// <param name="control">Target control.</param>
    private static void ClickCenter(MainWindow window, Control control)
    {
        window.UpdateLayout();
        var point = control.TranslatePoint(control.Bounds.WithX(0).WithY(0).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }

    /// <summary>Writes the agents of a line.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Describe(NodeProfile[] line) => string.Join(' ', Array.ConvertAll(line, static node => node.InstallationId));

    /// <summary>Creates an agent that is ready.</summary>
    /// <param name="hostId">Its host.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static NodeViewModel CreateNode(Guid hostId, string name) =>
        new(hostId, new(name, AgentKind.Claude, name, string.Empty, string.Empty, [], default), null, static () => { });

    /// <summary>Creates a master for this machine.</summary>
    /// <param name="store">Keeps its settings.</param>
    /// <param name="node">The node of this machine.</param>
    /// <param name="themes">The theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);

    /// <summary>Starts a task in the open project and waits for its end.</summary>
    /// <param name="main">The master.</param>
    /// <param name="prompt">What to do.</param>
    /// <returns>The conversation.</returns>
    private static async Task<ThreadViewModel> StartAsync(MainViewModel main, string prompt)
    {
        main.StartNew();
        main.Composer.Prompt = prompt;
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => !thread.IsActive);
        return thread;
    }

    /// <summary>Finds the row of a task that is shown.</summary>
    /// <param name="window">The window.</param>
    /// <param name="thread">The task.</param>
    /// <returns>The row.</returns>
    private static ListBoxItem FindRow(MainWindow window, ThreadViewModel thread)
    {
        window.UpdateLayout();
        ListBoxItem? row = null;
        foreach (var item in window.GetVisualDescendants())
        {
            row = item is ListBoxItem { IsEffectivelyVisible: true } found && found.DataContext == thread ? found : row;
        }

        return row!;
    }
}
