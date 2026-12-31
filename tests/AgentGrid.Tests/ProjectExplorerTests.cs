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

/// <summary>Exercises the project explorer in a running Master and isolated repository.</summary>
internal sealed class ProjectExplorerTests
{
    /// <summary>The initial file.</summary>
    private const string Source = "settings.json";

    /// <summary>The new directory.</summary>
    private const string Folder = "config";

    /// <summary>The relocated document.</summary>
    private const string Target = "config/project.json";

    /// <summary>Requested text for the replacement.</summary>
    private const string Query = "AgentGrid";

    /// <summary>The replacement text.</summary>
    private const string Replacement = "Release";

    /// <summary>A transient sharing violation must not silently exclude a matching file from project search.</summary>
    /// <returns>The search checks.</returns>
    [Test]
    internal async Task SearchRecoversFromBriefFileLock()
    {
        using var folder = new TestFolder();
        var file = Path.Combine(folder.Path, TestRepository.FileName);
        await File.WriteAllTextAsync(file, Query);
        Task<(ProjectHit[] Hits, int Skipped, bool Limited)> pending;
        await using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            pending = ProjectSearch.FindAsync(folder.Path, Query, StringComparison.Ordinal, CancellationToken.None);
            const int milliseconds = 30;
            await Task.Delay(milliseconds);
        }

        var result = await pending;
        await Assert.That(result.Hits).HasSingleItem();
        await Assert.That(result.Skipped).IsZero();
    }

    /// <summary>Checks live tab movement, format conversion, explicit search approval and blame.</summary>
    /// <returns>The Master test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EditorWorkflow() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Workspace review", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0] is { IsOnline: true, AllowsLocalEdits: true });
            var preferences = new DesktopPreferences();
            preferences.Bindings[nameof(ShortcutCommand.TogglePanel)] = "Ctrl+S";
            await Assert.That(main.SavePreferences(preferences)).IsTrue();
            await CreateAndMoveAsync(main.Board, window);
            await CheckAccessAsync(main, node);
            await ReplaceAsync(main, repository.Root, window);
            await main.Board.OpenFileAsync(TestRepository.FileName);
            var resource = main.Board.Active.Selected!.Resource;
            await resource.ToggleBlameAsync();
            await Assert.That(resource.Blame).Contains("Tester");
            await resource.ToggleBlameAsync();
            await Assert.That(resource.ShowingBlame).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Verifies that a changed file stops a multi-file replacement before the first write.</summary>
    /// <returns>The Master test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ConcurrentEditStopsReplace() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var project = new ProjectInfo(Guid.NewGuid(), "Conflict", string.Empty, [new(node.Settings.Id, folder.Path)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts[0] is { IsOnline: true, AllowsLocalEdits: true });
        var first = Path.Combine(folder.Path, "first.md");
        var second = Path.Combine(folder.Path, "second.md");
        await File.WriteAllTextAsync(first, Query);
        await File.WriteAllTextAsync(second, Query);
        var explorer = main.Board.Explorer;
        explorer.Query = Query;
        explorer.Replacement = Replacement;
        await explorer.FindAsync();
        await File.WriteAllTextAsync(second, "changed by another editor");
        explorer.ReplaceAll();
        main.Confirm.Accept();
        await Wait.UntilAsync(() => !explorer.Busy);
        await Assert.That(explorer.Message).Contains("Stopped");
        await Assert.That(await File.ReadAllTextAsync(first)).IsEqualTo(Query);
        await Assert.That(await File.ReadAllTextAsync(second)).IsEqualTo("changed by another editor");
    });

    /// <summary>Creates an editable file and keeps its live tab across a path change.</summary>
    /// <param name="board">The visible workspace.</param>
    /// <param name="window">The running Master.</param>
    /// <returns>The UI checks.</returns>
    private static async Task CreateAndMoveAsync(WorkspaceBoard board, MainWindow window)
    {
        await board.BrowseAsync();
        var explorer = board.Explorer;
        explorer.Destination = Folder;
        await explorer.NewFolderAsync();
        explorer.Destination = Source;
        await explorer.NewFileAsync();
        var resource = board.Left.Selected!.Resource;
        resource.Text = "{\"name\":\"AgentGrid\",\"version\":1}";
        await resource.FormatAsync();
        await Assert.That(resource.Text).Contains("\n");
        resource.OptionsVisible = true;
        resource.EncodingName = "UTF-16 LE";
        resource.LineEnding = "CRLF";
        window.UpdateLayout();
        foreach (var child in window.GetVisualDescendants())
        {
            if (child is not CodeEditor { IsEffectivelyVisible: true } editor)
            {
                continue;
            }

            _ = editor.FindControl<TextBox>("Editor")!.Focus();
            break;
        }

        var main = (MainViewModel)window.DataContext!;
        var pinned = main.Panel.IsPinned;
        window.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
        window.KeyRelease(Key.S, RawInputModifiers.Control, PhysicalKey.None, null);
        await Assert.That(main.Panel.IsPinned).IsEqualTo(pinned);
        await Wait.UntilAsync(() => !resource.Dirty);
        await Assert.That(resource.Dirty).IsFalse();
        await Assert.That(resource.DiskFormat).Contains("UTF-16 LE");
        await Pictures.SaveAsync(window, "project-editor");
        await board.BrowseAsync();
        explorer.Selected = Find(explorer, Source);
        explorer.Destination = Target;
        await explorer.MoveAsync();
        await Assert.That(board.Left.Selected!.Label).IsEqualTo(Target);
        explorer.Selected = Find(explorer, Folder);
        await explorer.OpenAsync();
        explorer.Selected = Find(explorer, Target);
        await explorer.OpenAsync();
        await Assert.That(board.Active.Selected!.Resource).IsEqualTo(resource);
        await Assert.That(board.Active.Pages.Count).IsEqualTo(1);
    }

    /// <summary>Exercises the read-only refusal and then restores the original permission.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="node">The isolated local node.</param>
    /// <returns>The live permission checks.</returns>
    private static async Task CheckAccessAsync(MainViewModel main, TestNode node)
    {
        var host = main.Hosts[0];
        var resource = main.Board.Left.Selected!.Resource;
        resource.Text += "\r\n";
        host.Link.SetLimits(node.Settings.Limits with { MaxPermission = PermissionLevel.ReadOnly });
        await Wait.UntilAsync(() => resource.ReadOnly);
        await resource.SaveAsync();
        await Assert.That(resource.Dirty).IsTrue();
        host.Link.SetLimits(node.Settings.Limits);
        await Wait.UntilAsync(() => !resource.ReadOnly);
        await resource.SaveAsync();
        await Assert.That(resource.Dirty).IsFalse().Because(resource.Status);
    }

    /// <summary>Checks review, cancellation, application and open-tab refresh.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="root">The project root.</param>
    /// <param name="window">The running Master.</param>
    /// <returns>The review checks.</returns>
    private static async Task ReplaceAsync(MainViewModel main, string root, MainWindow window)
    {
        await main.Board.BrowseAsync();
        var explorer = main.Board.Explorer;
        explorer.Query = Query;
        explorer.Replacement = Replacement;
        await explorer.FindAsync();
        await Assert.That(explorer.Hits.Length).IsEqualTo(1);
        explorer.Hit = explorer.Hits[0];
        await Pictures.SaveAsync(window, "project-explorer");
        await Assert.That(explorer.CanReplaceAll).IsTrue().Because(explorer.Message);
        explorer.ReplaceAll();
        await Assert.That(main.Confirm.IsOpen).IsTrue().Because(explorer.Message);
        main.Confirm.Cancel();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, Target))).Contains(Query);
        explorer.ReplaceFile();
        main.Confirm.Accept();
        await Wait.UntilAsync(() => !explorer.Busy);
        await Assert.That(explorer.Message).Contains("Saved");
        await Assert.That(main.Board.Active.Selected!.Resource.Text).Contains(Replacement);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(root, Target))).Contains(Replacement);
    }

    /// <summary>Looks up a visible tree item.</summary>
    /// <param name="explorer">The tree.</param>
    /// <param name="path">The expected path.</param>
    /// <returns>The requested row.</returns>
    /// <exception cref="InvalidOperationException">The row was missing.</exception>
    private static ExplorerEntry Find(ProjectExplorer explorer, string path)
    {
        foreach (var row in explorer.Entries)
        {
            if (row.Path == path)
            {
                return row;
            }
        }

        throw new InvalidOperationException($"Missing {path}. {explorer.Message}");
    }
}
