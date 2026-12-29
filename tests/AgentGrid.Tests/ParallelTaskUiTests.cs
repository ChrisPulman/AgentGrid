// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks simultaneous conversations through the master and a real host connection.</summary>
[NotInParallel]
internal sealed class ParallelTaskUiTests
{
    /// <summary>Number of independent tasks sharing the leader.</summary>
    private const int ConcurrentTasks = 2;

    /// <summary>Starting another task preserves each conversation's pending choices and answers.</summary>
    /// <param name="differentProject">Whether the second task uses another project.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PendingChoicesStayWithTheirTask(bool differentProject) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(new(Path.Combine(folder.Path, "master")), new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await OpenProjectAsync(main, folder, "first");

        var first = await StartAsync(main, FakeDriver.KnowPrompt);
        var firstProject = first.Project;
        var color = first.Questions.Current!;
        color.Options[0].IsChosen = true;
        first.Questions.Accept();
        var sizes = first.Questions.Current!;
        sizes.Options[0].IsChosen = true;

        if (differentProject)
        {
            await OpenProjectAsync(main, folder, "second");
        }

        var second = await StartAsync(main, FakeDriver.KnowPrompt);
        second.Questions.Current!.Options[1].IsChosen = true;
        await Assert.That((first.IsActive, second.IsActive)).IsEqualTo((true, true));
        await Assert.That(first.TaskId).IsNotEqualTo(second.TaskId);
        await Assert.That(first.Leader).IsEqualTo(second.Leader);
        await Assert.That(main.Threads.Count).IsEqualTo(ConcurrentTasks);
        await Assert.That(first.Project == second.Project).IsEqualTo(!differentProject);

        main.Open(first);
        window.UpdateLayout();
        await Assert.That(main.Projects.Selected.Info).IsEqualTo(firstProject);
        await Assert.That(first.Questions.Current).IsEqualTo(sizes);
        await Assert.That(color.IsAnswered).IsTrue();
        await Assert.That(color.Options[0].IsChosen).IsTrue();
        await Assert.That(sizes.Options[0].IsChosen).IsTrue();
        first.Questions.Accept();
        first.Questions.Current!.Own = "First task";
        first.Questions.Accept();
        await Wait.UntilAsync(() => !first.IsActive);
        await Assert.That(first.Lanes[1].GetAnswer()).IsEqualTo("Red;Small;First task");
        await Assert.That(second.IsActive).IsTrue();
        await Assert.That(second.Approvals.Count).IsEqualTo(1);

        main.Open(second);
        window.UpdateLayout();
        await Assert.That(second.Questions.Current!.Options[1].IsChosen).IsTrue();
        second.Questions.Accept();
        second.Questions.Current!.Options[1].IsChosen = true;
        second.Questions.Accept();
        second.Questions.Current!.Own = "Second task";
        second.Questions.Accept();
        await Wait.UntilAsync(() => !second.IsActive);
        await Assert.That(second.Lanes[1].GetAnswer()).IsEqualTo("Blue;Large;Second task");
        await Assert.That(first.Lanes[1].GetAnswer()).IsEqualTo("Red;Small;First task");
        window.Close();
    });

    /// <summary>Permission decisions reach only the selected conversation even with the same host and provider.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PermissionDecisionsStayWithTheirTask() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var first = await StartAsync(main, FakeDriver.AskPrompt);
        var second = await StartAsync(main, FakeDriver.AskPrompt);
        main.Open(first);
        first.Questions.Accept();
        await Wait.UntilAsync(() => !first.IsActive);
        await Assert.That(first.Lanes[1].GetAnswer()).IsEqualTo("allowed");
        await Assert.That(second.IsActive).IsTrue();
        await Assert.That(second.Questions.HasQuestions).IsTrue();
        main.Open(second);
        second.Questions.Refuse();
        await Wait.UntilAsync(() => !second.IsActive);
        await Assert.That(second.Lanes[1].GetAnswer()).IsEqualTo("denied");
    });

    /// <summary>Starts a separate task while earlier tasks remain waiting for the user.</summary>
    /// <param name="main">The master.</param>
    /// <param name="prompt">The scripted task.</param>
    /// <returns>The new waiting conversation.</returns>
    private static async Task<ThreadViewModel> StartAsync(MainViewModel main, string prompt)
    {
        main.StartNew();
        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"choice\",\"prompt\":\"{prompt}\"}}]}}\n.";
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        return thread;
    }

    /// <summary>Opens a project through the same finder used by the master.</summary>
    /// <param name="main">The master.</param>
    /// <param name="folder">The local project parent.</param>
    /// <param name="name">The project name.</param>
    /// <returns>The open operation.</returns>
    private static async Task OpenProjectAsync(MainViewModel main, TestFolder folder, string name)
    {
        var finder = main.Projects.Finder;
        finder.Open();
        finder.Folder = Directory.CreateDirectory(Path.Combine(folder.Path, name)).FullName;
        await finder.UseFolderAsync();
    }
}
