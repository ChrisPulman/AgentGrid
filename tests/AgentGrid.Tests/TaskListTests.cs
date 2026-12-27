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
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests the list of tasks with the real window and a real host.</summary>
[NotInParallel]
internal sealed class TaskListTests
{
    /// <summary>The first project.</summary>
    private const string Shop = "shop";

    /// <summary>A place inside a row, away from its edge.</summary>
    private const int Inset = 12;

    /// <summary>The second project.</summary>
    private const string Site = "site";

    /// <summary>Who leads a sample.</summary>
    private const string Leader = "Agent";

    /// <summary>What an older host says about a task.</summary>
    private static readonly RunSummary _older = new(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "go");

    /// <summary>Tasks are shown under their projects, and a click on one opens its project, every time.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClickOpensTheProject() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode("Studio PC");
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);

        var loose = await StartAsync(main, "no project at all");
        await OpenAsync(main, folder, Shop);
        var first = await StartAsync(main, "first of the shop");
        await OpenAsync(main, folder, Site);
        var site = await StartAsync(main, "of the site");
        main.Projects.Open(first.Project);
        var second = await StartAsync(main, "second of the shop");
        await Assert.That(Describe(main)).IsEqualTo($"{ProjectViewModel.NoneName}: no project at all; {Shop}: second of the shop, first of the shop; {Site}: of the site");
        await Pictures.SaveAsync(window, "tasks-light");

        await ClickAsync(window, site);
        await Assert.That(main.Selected).IsEqualTo(site);
        await Assert.That(main.Projects.Selected.Name).IsEqualTo(Site);
        await Assert.That(main.Tasks.Groups[1].Selected).IsNull();
        await ClickAsync(window, first);
        await Assert.That(main.Projects.Selected.Name).IsEqualTo(Shop);
        await Assert.That(main.Tasks.Groups[^1].Selected).IsNull();
        await ClickAsync(window, loose);
        await Assert.That(main.Projects.Selected.IsNone).IsTrue();

        // The task is shown already, but the user has opened another project since.
        main.Projects.Open(site.Project);
        await ClickAsync(window, loose);
        await Assert.That(main.Projects.Selected.IsNone).IsTrue();
        foreach (var key in (Key[])[Key.Enter, Key.Space])
        {
            main.Projects.Open(site.Project);
            _ = FindRow(window, loose).Focus();
            window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(main.Projects.Selected.IsNone).IsTrue();
        }

        // This would take the mark away from a task that is still shown.
        await ClickAsync(window, loose, RawInputModifiers.Control);
        await Assert.That(main.Tasks.Groups[0].Selected).IsEqualTo(loose);

        // A project that was taken off the list comes back with its task.
        await ClickAsync(window, second);
        main.Projects.Remove(second.Project!);
        await Assert.That(main.Projects.FindSame(second.Project!)).IsNull();
        await Assert.That(Describe(main)).IsEqualTo($"{ProjectViewModel.NoneName}: no project at all; {Site}: of the site; {Shop}: second of the shop, first of the shop");
        await ClickAsync(window, first);
        await Assert.That(main.Projects.Selected.Name).IsEqualTo(Shop);
        window.Close();
    });

    /// <summary>The rows keep their look when a task starts while another one is shown.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RowsLookTheSame() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var first = await StartAsync(main, "first");
        window.UpdateLayout();
        var look = FindRow(window, first).CornerRadius;
        await Assert.That(look.TopLeft).IsGreaterThan(0);

        main.Ask("second");
        await Wait.UntilAsync(() => main.Threads.Count > 1);
        window.UpdateLayout();
        foreach (var thread in main.Threads)
        {
            await Assert.That(FindRow(window, thread).CornerRadius).IsEqualTo(look);
        }

        window.Close();
    });

    /// <summary>A folder that was opened twice, or by two masters, is one group also when it is not on the user's list.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SameFolderIsOneGroup() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(node, folder, themes);
        ProjectFolder[] place = [new(node.Settings.Id, folder.Path)];
        foreach (var title in (string[])["one", "two"])
        {
            var project = new ProjectInfo(Guid.NewGuid(), Shop, string.Empty, place);
            main.Tasks.Add(new(_older with { RunId = Guid.NewGuid(), Prompt = title, Project = project, Leader = Leader }, Guid.Empty, static (_, _) => { }, new NoQueues()));
        }

        await Assert.That(Describe(main)).IsEqualTo($"{Shop}: two, one");
    });

    /// <summary>A master that was started later gets the projects of older tasks from their host.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OlderTasksKnowTheirProject() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using (var first = CreateMain(node, folder, themes))
        {
            await Wait.UntilAsync(() => first.Orchestrators.Count == 1);
            await OpenAsync(first, folder, Shop);
            _ = await StartAsync(first, "an older task");
        }

        using var other = new TestFolder();
        await using var main = CreateMain(node, other, themes);
        await Wait.UntilAsync(() => main.Threads.Count == 1);
        await Assert.That(main.Projects.Selected.IsNone).IsTrue();
        await Assert.That(Describe(main)).IsEqualTo($"{Shop}: an older task");
        await Wait.UntilAsync(() => main.Threads[0].Main.Node == "Agent of Host on Host");

        main.Open(main.Threads[0]);
        await Assert.That(main.Projects.Selected.Info.FindFolder(node.Settings.Id)).IsEqualTo(Path.Combine(folder.Path, Shop));
        await Wait.UntilAsync(() => main.Projects.Selected.Place is not null);
    });

    /// <summary>An older host does not say to which project a task belongs. That does not take the task out of its project, and a click does not close the open one.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OlderHostDoesNotTakeTheProject() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(node, folder, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await OpenAsync(main, folder, Shop);
        var open = main.Projects.Selected;
        var known = new ThreadViewModel(_older with { Project = open.Info, Leader = Leader }, Guid.Empty, static (_, _) => { }, new NoQueues());
        known.Restart(_older, Guid.Empty);
        await Assert.That(known.Project).IsEqualTo(open.Info);

        var unknown = new ThreadViewModel(_older, Guid.Empty, static (_, _) => { }, new NoQueues());
        main.Open(unknown);
        await Assert.That(main.Projects.Selected).IsEqualTo(open);
        main.Open(new(_older with { Leader = Leader }, Guid.Empty, static (_, _) => { }, new NoQueues()));
        await Assert.That(main.Projects.Selected.IsNone).IsTrue();

        // After its update, the host tells it.
        await Assert.That(unknown.Learn(_older)).IsFalse();
        await Assert.That(unknown.Learn(_older with { Project = open.Info, Leader = Leader })).IsTrue();
        await Assert.That(unknown.Project).IsEqualTo(open.Info);
        await Assert.That(unknown.Learn(_older with { Leader = Leader })).IsFalse();
    });

    /// <summary>A closed group still shows that one of its tasks waits for the user.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClosedGroupShowsQuestions() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Write a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        var group = main.Tasks.Groups[0];
        await Assert.That((thread.StateText, group.Tone, group.IsStateShown)).IsEqualTo(("Needs you", Tone.Warning, false));
        group.IsExpanded = false;
        await Assert.That(group.IsStateShown).IsTrue();
        await Assert.That(group.ToString()).IsEqualTo("No project, needs you");
        await Pictures.SaveAsync(window, "tasks-closed-dark");

        thread.Questions.Accept();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That((group.Summary, group.Tone)).IsEqualTo(("1 task", Tone.Idle));

        // A screen reader reads the state of now, and no empty box opens at the mouse.
        foreach (var item in window.GetVisualDescendants())
        {
            if (item is not ToggleButton button || button.DataContext != group)
            {
                continue;
            }

            await Assert.That(AutomationProperties.GetName(button)).IsEqualTo("No project, 1 task");
            await Assert.That(ToolTip.GetTip(button)).IsNull();
        }

        window.Close();
    });

    /// <summary>Creates a master for this machine.</summary>
    /// <param name="node">The node of this machine.</param>
    /// <param name="folder">Where the master keeps its settings.</param>
    /// <param name="themes">The theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(TestNode node, TestFolder folder, ThemeService themes)
    {
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        return new(new(Path.Combine(folder.Path, "master")), new(), themes, local, AvaloniaScheduler.Instance);
    }

    /// <summary>Opens a folder as a project.</summary>
    /// <param name="main">The master.</param>
    /// <param name="folder">Where the projects are.</param>
    /// <param name="name">The project.</param>
    /// <returns>A task that ends when it is open.</returns>
    private static async Task OpenAsync(MainViewModel main, TestFolder folder, string name)
    {
        var finder = main.Projects.Finder;
        finder.Open();
        finder.Folder = Directory.CreateDirectory(Path.Combine(folder.Path, name)).FullName;
        await finder.UseFolderAsync();
        await Assert.That(main.Projects.Selected.Name).IsEqualTo(name);
    }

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

    /// <summary>Writes the groups with their tasks.</summary>
    /// <param name="main">The master.</param>
    /// <returns>The text.</returns>
    private static string Describe(MainViewModel main)
    {
        var groups = new List<string>();
        foreach (var group in main.Tasks.Groups)
        {
            var titles = new List<string>();
            foreach (var thread in group.Threads)
            {
                titles.Add(thread.Title);
            }

            groups.Add($"{group.Name}: {string.Join(", ", titles)}");
        }

        return string.Join("; ", groups);
    }

    /// <summary>Clicks on a task.</summary>
    /// <param name="window">The window.</param>
    /// <param name="thread">What to click on.</param>
    /// <param name="modifiers">The keys that are held down.</param>
    /// <returns>A task that ends when the click has been handled.</returns>
    private static async Task ClickAsync(MainWindow window, ThreadViewModel thread, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.UpdateLayout();
        var place = FindRow(window, thread).TranslatePoint(new(Inset, Inset), window)!.Value;
        window.MouseDown(place, MouseButton.Left, modifiers);
        window.MouseUp(place, MouseButton.Left, modifiers);
        await Task.Yield();
    }

    /// <summary>Finds the row of a task.</summary>
    /// <param name="window">The window.</param>
    /// <param name="thread">The task.</param>
    /// <returns>The row.</returns>
    private static ListBoxItem FindRow(MainWindow window, ThreadViewModel thread)
    {
        ListBoxItem? row = null;
        foreach (var item in window.GetVisualDescendants())
        {
            row = item is ListBoxItem found && found.DataContext == thread ? found : row;
        }

        return row!;
    }
}
