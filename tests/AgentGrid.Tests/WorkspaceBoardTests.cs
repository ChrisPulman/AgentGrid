// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies per-project resources and focus through the running Master.</summary>
internal sealed class WorkspaceBoardTests
{
    /// <summary>The terminal tab kind.</summary>
    private const string ShellTab = "terminal";

    /// <summary>A local document in the isolated workspace.</summary>
    private const string Document = "notes.md";

    /// <summary>An address that must never be opened by restore.</summary>
    private const string Address = "https://example.org/guide";

    /// <summary>Verifies setup and cancellation before adding project-specific resources.</summary>
    /// <returns>The running Master checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ChooseProjectBeforeTerminal() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var project = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(profile.Path);
        await using var main = Create(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
            var empty = main.Board;
            main.Panel.IsPinned = false;
            window.OnBoardTerminal(null, new());
            var finder = window.Wide.OpenProject.Flyout!;
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            await Assert.That(finder.IsOpen).IsTrue();
            await Assert.That(empty.Active.Pages.Count).IsEqualTo(0);
            await Assert.That(main.Projects.Selected.IsNone).IsTrue();
            finder.Hide();
            await Wait.UntilAsync(() => !main.Projects.Finder.IsBusy);
            main.Projects.Finder.Folder = project.Path;
            await main.Projects.Finder.UseFolderAsync();
            await Wait.UntilAsync(() => !main.Projects.Selected.IsNone);
            var selected = main.Projects.Selected;
            main.Projects.Selected = main.Projects.Items[0];
            window.OnBoardDiff(null, new());
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            await Assert.That(window.Wide.ProjectSelector.IsDropDownOpen).IsTrue();
            await Assert.That(empty.Active.Pages.Count).IsEqualTo(0);
            window.Wide.ProjectSelector.IsDropDownOpen = false;
            main.Projects.Selected = selected;
            window.OnBoardTerminal(null, new());
            await Wait.UntilAsync(() => main.Board.Active.Selected?.Resource.Terminal is not null);
            await Assert.That(main.Board.Active.Selected!.Resource.Terminal!.Attached).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks search, live transfers, pinning and missing-resource restoration.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RestoresWorkspace() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var project = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var first = new ProjectInfo(Guid.NewGuid(), "Compiler", string.Empty, [new(node.Settings.Id, project.Path)]);
        var second = new ProjectInfo(Guid.NewGuid(), "Other workspace", string.Empty, []);
        var path = Path.Combine(project.Path, Document);
        await File.WriteAllTextAsync(path, "# Release notes\n\nRun the workspace checks before publishing.");
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [first, second], ProjectId = first.Id });
        await using (var main = Create(store, node, themes))
        {
            var window = new MainWindow { DataContext = main };
            window.Show();
            try
            {
                await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
                await EditAsync(main, window);
                await SwitchAsync(main, window);
            }
            finally
            {
                window.Close();
            }
        }

        File.Delete(path);
        await using var restored = Create(store, node, themes);
        var next = new MainWindow { DataContext = restored };
        next.Show();
        try
        {
            await CheckRestoreAsync(restored.Board, next);
        }
        finally
        {
            next.Close();
        }
    });

    /// <summary>Resizes both groups with pointer input and checks durable dimensions.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DragSplitters() => HeadlessApp.RunAsync(static async () =>
    {
        const int distance = 54;
        using var profile = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(profile.Path);
        await using var main = Create(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            var board = main.Board;
            board.Toggle();
            window.UpdateLayout();
            var previous = board.Height;
            var split = board.Ratio;
            var dock = window.FindControl<WorkspaceDock>(nameof(Dock))!;
            Drag(window, window.FindControl<GridSplitter>("BoardHeight")!, new(0, -distance));
            await Assert.That(board.Height).IsGreaterThan(previous);
            Drag(window, dock.FindControl<GridSplitter>("Divider")!, new(distance, 0));
            await Assert.That(board.Ratio).IsGreaterThan(split);
            var saved = new WorkspaceLayoutStore(profile.Path).Load(main.Projects.Selected.Info.Id.ToString("N"));
            await Assert.That(saved.Height).IsEqualTo(board.Height);
            await Assert.That(saved.Ratio).IsEqualTo(board.Ratio);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Distinguishes live shells and checks their project ownership across tab switches.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TerminalIdentity() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var folder = new TestFolder();
        using var other = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var first = new ProjectInfo(Guid.NewGuid(), "One", string.Empty, [new(node.Settings.Id, folder.Path)]);
        var second = new ProjectInfo(Guid.NewGuid(), "Two", string.Empty, [new(node.Settings.Id, other.Path)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [first, second], ProjectId = first.Id });
        await using var main = Create(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
            TerminalConsent.Set(node.Folder, folder.Path, string.Empty, true);
            var board = main.Board;
            await board.AddAsync(new(ShellTab, string.Empty));
            var page = board.Active.Selected!;
            var pane = page.Resource.Terminal!;
            pane.Shell = OperatingSystem.IsWindows() ? "cmd" : "sh";
            await pane.StartAsync();
            await Assert.That(pane.CanSend).IsTrue();
            await Assert.That(page.Title).IsEqualTo($"Terminal 1 · {pane.Shell}");
            await board.AddAsync(new(ShellTab, string.Empty));
            var next = board.Active.Selected!;
            next.Resource.Terminal!.Shell = pane.Shell;
            await Assert.That(next.Title).IsEqualTo($"Terminal 2 · {pane.Shell}");
            board.Move();
            board.Pin();
            await Assert.That(board.Active.Selected!.Title).IsEqualTo($"★  Terminal 2 · {pane.Shell}");
            main.Projects.Open(second);
            pane.UseOutput("private output");
            await Assert.That(main.Composer.Prompt).DoesNotContain("private output");
            main.Projects.Open(first);
            await Assert.That(main.Board).IsSameReferenceAs(board);
            await Assert.That(pane.CanSend).IsTrue();
            pane.UseOutput("reviewed output");
            await Assert.That(main.Composer.Prompt).Contains("reviewed output");
            main.Projects.Remove(first);
            main.Projects.Open(first);
            await Assert.That(ReferenceEquals(main.Board, board)).IsFalse();
            await Wait.UntilAsync(() => !pane.Attached);
            await Assert.That(main.Board.Left.Selected!.Resource.Terminal!.Attached).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks an actual project diff beside an explicitly started shell.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShellAndDiff() => HeadlessApp.RunAsync(static async () =>
    {
        const string edit = "Version two";
        using var profile = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var first = new ProjectInfo(Guid.NewGuid(), "Release review", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [first], ProjectId = first.Id });
        await using var main = Create(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline && !main.Projects.Selected.IsBusy);
            repository.Write(TestRepository.FileName, edit);
            await main.Projects.Selected.RefreshAsync();
            var board = main.Board;
            await board.AddAsync(new("diff", string.Empty));
            var diff = board.Left.Selected!.Resource;
            diff.DiffFile = main.Projects.Selected.Changes[0];
            await diff.ReadDiffAsync();
            await Assert.That(diff.DiffText).Contains(edit);
            await Assert.That(main.Projects.Selected.IsComparing).IsFalse();
            board.Activate(board.Right);
            TerminalConsent.Set(node.Folder, repository.Root, string.Empty, true);
            await board.AddAsync(new(ShellTab, string.Empty));
            var pane = board.Right.Selected!.Resource.Terminal!;
            await Pictures.SaveAsync(window, "workspace-start");
            Execute(window, pane, "Start");
            await Wait.UntilAsync(() => pane.CanSend);
            await Assert.That(pane.Live).IsTrue();
            pane.ToggleScreen();
            pane.Input = "echo workspace-ready";
            Execute(window, pane, "Send");
            await Wait.UntilAsync(() => pane.Output.Contains("workspace-ready", StringComparison.Ordinal));
            await VerifyControlsAsync(window, pane);
            await Pictures.SaveAsync(window, "workspace-light");
            pane.ToggleScreen();
            await VerifyLiveKeysAsync(window, pane);
            await board.ClosePageAsync();
            await Assert.That(board.Right.Pages.Count).IsEqualTo(0);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks that a live shell owns its keys until the user switches to review.</summary>
    /// <param name="window">Master hosting the workspace.</param>
    /// <param name="pane">The selected shell.</param>
    /// <returns>Completion of the interaction checks.</returns>
    private static async Task VerifyLiveKeysAsync(MainWindow window, TerminalPaneViewModel pane)
    {
        var surface = window.FindDescendantOfType<TerminalSurface>()!;
        await Wait.UntilAsync(() => surface.IsEffectivelyVisible);
        await Assert.That(surface.Focus()).IsTrue();
        Press(window, Key.P, RawInputModifiers.Control);
        await Assert.That(surface.IsFocused).IsTrue();
        Press(window, Key.F6, RawInputModifiers.None);
        await Assert.That(surface.IsFocused).IsTrue();
        Press(window, Key.T, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Assert.That(pane.Reviewing).IsTrue();
        var transcript = window.FocusManager?.GetFocusedElement() as TextBox;
        await Assert.That(transcript?.DataContext).IsSameReferenceAs(pane);
        await Assert.That(transcript!.IsReadOnly).IsTrue();
    }

    /// <summary>Opens the compact workspace controls on the correct active session.</summary>
    /// <param name="window">The running Master.</param>
    /// <param name="pane">The terminal in the active group.</param>
    /// <returns>The rendered control checks.</returns>
    /// <exception cref="InvalidOperationException">The controls were missing.</exception>
    private static async Task VerifyControlsAsync(MainWindow window, TerminalPaneViewModel pane)
    {
        foreach (var view in window.GetVisualDescendants())
        {
            if (view is not Button { Content: "Terminal controls", Flyout: Flyout { Content: StackPanel panel } flyout } button || button.DataContext != pane)
            {
                continue;
            }

            flyout.ShowAt(button);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            await Assert.That(panel.FindDescendantOfType<TerminalKeys>()?.DataContext).IsSameReferenceAs(pane);
            await Assert.That(panel.FindDescendantOfType<TerminalSize>()?.DataContext).IsSameReferenceAs(pane);
            await Pictures.SaveAsync(window, "workspace-terminal-controls");
            flyout.Hide();
            return;
        }

        throw new InvalidOperationException("Missing workspace terminal controls.");
    }

    /// <summary>Drags the center of the specified splitter.</summary>
    /// <param name="window">The visible Master.</param>
    /// <param name="splitter">The splitter.</param>
    /// <param name="delta">The movement.</param>
    private static void Drag(MainWindow window, GridSplitter splitter, Vector delta)
    {
        var point = splitter.TranslatePoint(splitter.Bounds.WithX(0).WithY(0).Center, window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseMove(point + delta);
        window.UpdateLayout();
        window.MouseUp(point + delta, MouseButton.Left);
        window.UpdateLayout();
    }

    /// <summary>Executes the command bound to a visible shell control.</summary>
    /// <param name="window">The running Master.</param>
    /// <param name="pane">The intended session.</param>
    /// <param name="label">The button caption.</param>
    /// <exception cref="InvalidOperationException">A shell action has no visible control.</exception>
    private static void Execute(MainWindow window, TerminalPaneViewModel pane, string label)
    {
        foreach (var view in window.GetVisualDescendants())
        {
            if (view is not Button { Content: string caption, Command: { } command } button || button.DataContext != pane || caption != label || !button.IsEffectivelyVisible)
            {
                continue;
            }

            command.Execute(button.CommandParameter);
            return;
        }

        throw new InvalidOperationException($"Missing shell action {label}.");
    }

    /// <summary>Constructs the Master against the same private profile.</summary>
    /// <param name="store">The profile.</param>
    /// <param name="node">The local host.</param>
    /// <param name="themes">The active theme.</param>
    /// <returns>The Master.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static MainViewModel Create(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);

    /// <summary>Exercises the real keyboard routes and protects edits.</summary>
    /// <param name="main">The current Master.</param>
    /// <param name="window">The visible window.</param>
    /// <returns>The checks.</returns>
    private static async Task EditAsync(MainViewModel main, MainWindow window)
    {
        var board = main.Board;
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        Press(window, Key.P, primary);
        var input = window.FindControl<TextBox>("QuickOpen")!;
        await Assert.That(input.IsFocused).IsTrue();
        input.Text = Document;
        await Wait.UntilAsync(() => board.Results is [{ Label: Document }]);
        Press(window, Key.Enter, RawInputModifiers.None);
        await Wait.UntilAsync(() => board.Active.Selected?.Resource.Ready == true);
        var page = board.Active.Selected!;
        page.Resource.Text += "\nReady for review.";
        await board.ClosePageAsync();
        await Assert.That(board.Warning).Contains("Save");
        main.Tasks.RemoveProject();
        await Assert.That(main.Confirm.Text).Contains("Save or revert");
        main.Confirm.Cancel();
        var quit = false;
        main.QuitWorkspace(() => quit = true);
        await Assert.That(quit).IsFalse();
        main.Confirm.Cancel();
        await page.Resource.SaveAsync();
        await Assert.That(page.Resource.Dirty).IsFalse();
        Press(window, Key.Right, primary | RawInputModifiers.Alt | RawInputModifiers.Shift);
        await Assert.That(board.Right.Selected).IsEqualTo(page);
        board.Pin();
        await board.ClosePageAsync();
        await Assert.That(board.Warning).Contains("Unpin");
        Press(window, Key.Left, primary | RawInputModifiers.Alt);
        await Assert.That(board.Active).IsEqualTo(board.Left);
    }

    /// <summary>Opens other resources and restores project isolation.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="window">The Master window.</param>
    /// <returns>The checks.</returns>
    private static async Task SwitchAsync(MainViewModel main, MainWindow window)
    {
        const int height = 360;
        const double ratio = 0.6;
        var board = main.Board;
        await board.SearchAsync(Address);
        await board.ChooseAsync(board.Results[0]);
        await Assert.That(board.Left.Selected!.Resource.CanOpen).IsTrue();
        await board.AddAsync(new(ShellTab, string.Empty));
        await Assert.That(board.Left.Selected!.Resource.Terminal!.CanSend).IsFalse();
        await board.SearchAsync(ShellTab);
        await Assert.That(board.Results[0].Page).IsEqualTo(board.Left.Selected);
        board.StopSearch();
        board.Activate(board.Right);
        board.Resize(height, ratio);
        await Pictures.SaveAsync(window, "workspace-dark");
        await board.SearchAsync("Other workspace");
        await board.ChooseAsync(board.Results[0]);
        await Assert.That(main.Board.Open).IsFalse();
        await Assert.That(main.Board.Left.Pages.Count).IsEqualTo(0);
        main.Projects.Selected = main.Projects.Items[1];
        await Assert.That(main.Board).IsEqualTo(board);
    }

    /// <summary>Checks missing references, idle resources and restored keyboard focus.</summary>
    /// <param name="board">The restored board.</param>
    /// <param name="window">The restored window.</param>
    /// <returns>The checks.</returns>
    private static async Task CheckRestoreAsync(WorkspaceBoard board, MainWindow window)
    {
        const int height = 360;
        const double ratio = 0.6;
        await Assert.That(board.Open).IsTrue();
        await Assert.That(board.Height).IsEqualTo(height);
        await Assert.That(board.Ratio).IsEqualTo(ratio);
        await Assert.That(board.Active).IsEqualTo(board.Right);
        await Assert.That(board.Right.Selected!.Pinned).IsTrue();
        await Assert.That(board.Left.Selected!.Reference.Kind).IsEqualTo(ShellTab);
        await Assert.That(board.Left.Pages[0].Reference.Target).IsEqualTo(Address);
        await Assert.That(board.Left.Selected.Resource.Terminal?.CanSend == true).IsFalse();
        await Wait.UntilAsync(() => board.Right.Selected.Resource.Status.Contains("unavailable", StringComparison.OrdinalIgnoreCase));
        await Pictures.SaveAsync(window, "workspace-missing");
        var dock = window.FindControl<WorkspaceDock>(nameof(Dock))!;
        await Assert.That(dock.FindControl<WorkspaceStack>("Second")!.IsKeyboardFocusWithin).IsTrue();
    }

    /// <summary>Sends one complete keystroke.</summary>
    /// <param name="window">The active window.</param>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">The held modifiers.</param>
    private static void Press(MainWindow window, Key key, RawInputModifiers modifiers)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }
}
