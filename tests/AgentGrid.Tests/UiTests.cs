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
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests the desktop application with real hosts and fake agents.</summary>
[NotInParallel]
internal sealed class UiTests
{
    /// <summary>The variable that names a folder for pictures of the window.</summary>
    private const string PictureVariable = "AGENTGRID_PICTURES";

    /// <summary>The name of the first host.</summary>
    private const string Studio = "Studio PC";

    /// <summary>The name of the second host.</summary>
    private const string Server = "Build server";

    /// <summary>The first sub-task.</summary>
    private const string Api = """{"id":"api","title":"Write the endpoint","node":"n2","prompt":"Add GET /health to the service and return the build version."}""";

    /// <summary>The second sub-task.</summary>
    private const string Docs = """{"id":"docs","title":"Update the docs","after":["api"],"prompt":"# Health check\nDescribe it.\n```http\nGET /health\n```\nKeep it short."}""";

    /// <summary>The task the tests use.</summary>
    private const string Task = $"Add a health check to the service\n{FakeDriver.PlanMark}{{\"tasks\":[{Api},{Docs}]}}\n";

    /// <summary>How long bindings and layout may take.</summary>
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(100);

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
        var settings = new MasterSettings { Hosts = [new(south.Settings.Id, Server, "127.0.0.1", south.Relay.Port, remote.Fingerprint, remote.Token)] };
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, north.Settings.Id, Studio, north.Endpoint);
        await using var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Hosts[1].Nodes.Count == 1 && main.Hosts[1].Nodes[0].IsReady);
        await SaveAsync(window, "start-light");

        main.ToggleOrchestrator(main.Hosts[1].Nodes[0]);
        await Assert.That(main.Hosts[1].Nodes[0].Rank).IsEqualTo(main.Orchestrators.Count);
        main.Composer.Prompt = Task;
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => !thread.IsActive);

        await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(thread.Lanes.Count).IsEqualTo(main.Hosts.Count + 1);
        await Assert.That(thread.Lanes[1].Place).Contains(Server);
        await Assert.That(thread.Lanes[1].GetAnswer()).Contains("GET /health");
        await SaveAsync(window, "task-light");

        var isDark = false;
        using var subscription = themes.IsDark.Subscribe(value => isDark = value);
        thread.SelectedLane = thread.Lanes[^1];
        main.Theme = ThemeChoice.Dark;
        await Assert.That(isDark).IsTrue();
        await Assert.That(window.ActualThemeVariant).IsEqualTo(ThemeVariant.Dark);
        await SaveAsync(window, "task-dark");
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
        var local = new LocalNode(null, node.Settings.Id, Studio, node.Endpoint);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);

        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Write a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n";
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        await SaveAsync(window, "approval-dark");
        thread.Approvals[0].Allow();
        await Wait.UntilAsync(() => !thread.IsActive);

        await Assert.That(thread.Lanes[1].GetAnswer()).IsEqualTo("allowed");
        await Assert.That(thread.Approvals).IsEmpty();
        window.Close();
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
        var local = new LocalNode(null, node.Settings.Id, Studio, node.Endpoint);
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
        await SaveAsync(window, "project-light");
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
        await SaveAsync(window, "conflict-dark");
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
        var local = new LocalNode(null, node.Settings.Id, Studio, node.Endpoint);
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
        await SaveAsync(window, "prompt-dark");
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Threads is [{ IsActive: false }]);
        var request = node.Driver.Requests.ToArray()[0];
        await Assert.That(request.Files.Length).IsEqualTo(request.Attachments.Length);
        await Assert.That(request.Prompt).Contains(Words).And.Contains("- painting: me");
        await Assert.That(main.Composer.HasAttachments).IsFalse();
        await Assert.That(Directory.GetFiles(Path.Combine(folder.Path, "pasted"))).IsEmpty();
        window.Close();
    });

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

    /// <summary>Saves a picture of the window when a folder for pictures is set.</summary>
    /// <param name="window">The window.</param>
    /// <param name="name">The name of the picture.</param>
    /// <returns>A task that ends when the picture is saved.</returns>
    private static async Task SaveAsync(Window window, string name)
    {
        // Let bindings and layout finish.
        await System.Threading.Tasks.Task.Delay(_settle);
        using var picture = window.CaptureRenderedFrame();
        await Assert.That(picture).IsNotNull();
        if (Environment.GetEnvironmentVariable(PictureVariable) is { Length: > 0 } folder)
        {
            picture!.Save(Path.Combine(folder, $"{name}.png"), PngBitmapEncoderOptions.Default);
        }
    }
}
