// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks automatic workspace width and access to hidden tab groups.</summary>
[NotInParallel]
internal sealed class WorkspaceWidthTests
{
    /// <summary>Saved split fraction.</summary>
    private const double Ratio = 0.6;

    /// <summary>Expanded workspace height.</summary>
    private const int Height = 360;

    /// <summary>Group splitter.</summary>
    private const string DividerName = "Divider";

    /// <summary>Control identifying the inactive group.</summary>
    private const string RevealButton = "OtherGroup";

    /// <summary>Empty inactive groups release their width without losing navigation or geometry.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReclaimsUnusedGroup() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(profile.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
            var board = main.Board;
            board.Toggle();
            board.Resize(Height, Ratio);
            var dock = window.FindControl<WorkspaceDock>(nameof(Dock))!;
            var first = dock.FindControl<WorkspaceStack>("First")!;
            var second = dock.FindControl<WorkspaceStack>("Second")!;
            var groups = dock.FindControl<Grid>("Groups")!;
            await Assert.That(first.IsVisible && second.IsVisible && dock.FindControl<GridSplitter>(DividerName)!.IsVisible).IsTrue();
            await board.AddAsync(new("terminal", string.Empty));
            window.UpdateLayout();
            await Assert.That(first.IsVisible).IsTrue();
            await Assert.That(second.IsVisible || dock.FindControl<GridSplitter>(DividerName)!.IsVisible).IsFalse();
            await Assert.That(groups.ColumnDefinitions[2].Width.Value).IsEqualTo(0);
            await Assert.That(groups.ColumnDefinitions[2].MinWidth).IsEqualTo(0);
            await Assert.That(first.FindControl<Button>(RevealButton)!.IsVisible).IsTrue();
            dock.SaveSize();
            await Assert.That(board.Ratio).IsEqualTo(Ratio);
            first.FindControl<Button>(RevealButton)!.RaiseEvent(new(Button.ClickEvent));
            window.UpdateLayout();
            await Assert.That(board.Active).IsEqualTo(board.Right);
            await Assert.That(first.IsVisible && second.IsVisible && dock.FindControl<GridSplitter>(DividerName)!.IsVisible).IsTrue();
            await Assert.That(second.IsKeyboardFocusWithin).IsTrue();
            await board.AddAsync(new("terminal", string.Empty));
            board.Activate(board.Left);
            await board.ClosePageAsync();
            window.UpdateLayout();
            await Assert.That(first.IsVisible && second.IsVisible).IsTrue();
            board.Activate(board.Right);
            window.UpdateLayout();
            await Assert.That(first.IsVisible).IsFalse();
            await Assert.That(second.FindControl<Button>(RevealButton)!.IsVisible).IsTrue();
            board.Move();
            window.UpdateLayout();
            await Assert.That(board.Active).IsEqualTo(board.Left);
            await Assert.That(first.IsVisible).IsTrue();
            await Assert.That(second.IsVisible).IsFalse();
            await board.ClosePageAsync();
            window.UpdateLayout();
            await Assert.That(first.IsVisible && second.IsVisible && dock.FindControl<GridSplitter>(DividerName)!.IsVisible).IsTrue();
            await Assert.That(groups.ColumnDefinitions[0].Width.Value).IsEqualTo(Ratio);
        }
        finally
        {
            window.Close();
        }
    });
}
