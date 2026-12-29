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
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests dragging, fitting and remembering both sidebar widths.</summary>
[NotInParallel]
internal sealed class SidebarWidthTests
{
    /// <summary>Drag distance in pixels.</summary>
    private const double DragDistance = 80;

    /// <summary>Min left in pixels.</summary>
    private const double MinLeft = 240;

    /// <summary>Default left in pixels.</summary>
    private const double DefaultLeft = 260;

    /// <summary>Center space in pixels.</summary>
    private const double CenterSpace = 320;

    /// <summary>Min right in pixels.</summary>
    private const double MinRight = 330;

    /// <summary>Wider left in pixels.</summary>
    private const double WiderLeft = 340;

    /// <summary>Default right in pixels.</summary>
    private const double DefaultRight = 350;

    /// <summary>Wider right in pixels.</summary>
    private const double WiderRight = 430;

    /// <summary>Past edge in pixels.</summary>
    private const double PastEdge = 1000;

    /// <summary>Original width in pixels.</summary>
    private const double OriginalWidth = 1340;

    /// <summary>Both resize handles change the actual panes and remember the chosen sizes.</summary>
    /// <param name="choice">The theme shown in the screenshots.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WidthsAreRemembered(ThemeChoice choice) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, choice);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Theme = choice });
        await using (var main = CreateMain(store, node, themes))
        {
            var window = new MainWindow { DataContext = main };
            window.Show();
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
            window.UpdateLayout();
            await Assert.That((main.Panel.IsPinned, main.RightPanel.IsPinned)).IsEqualTo((true, true));
            await CheckWidthsAsync(window, DefaultLeft, DefaultRight);

            Drag(window, window.LeftGrip, DragDistance);
            Drag(window, window.RightGrip, -DragDistance);
            await Assert.That((main.Panel.Width, main.RightPanel.Width)).IsEqualTo((WiderLeft, WiderRight));
            await CheckWidthsAsync(window, WiderLeft, WiderRight);
            await Assert.That((store.Load().PanelWidth, store.Load().RightPanelWidth)).IsEqualTo((WiderLeft, WiderRight));
            await Pictures.SaveAsync(window, $"sidebar-resized-{choice}");
            window.Close();
        }

        await using var restored = CreateMain(store, node, themes);
        var next = new MainWindow { DataContext = restored };
        next.Show();
        await Wait.UntilAsync(() => restored.Orchestrators.Count == 1);
        next.UpdateLayout();
        await Assert.That((restored.Panel.Width, restored.RightPanel.Width)).IsEqualTo((WiderLeft, WiderRight));
        await CheckWidthsAsync(next, WiderLeft, WiderRight);

        next.Width = next.MinWidth;
        await Wait.UntilAsync(() => Dispatcher.UIThread.Invoke(() => next.ClientSize.Width <= next.MinWidth));
        next.UpdateLayout();
        await Assert.That(next.Side.OpenPaneLength).IsGreaterThanOrEqualTo(MinLeft);
        await Assert.That(next.RightSide.OpenPaneLength).IsGreaterThanOrEqualTo(MinRight);
        await Assert.That(next.Side.OpenPaneLength + next.RightSide.OpenPaneLength).IsLessThanOrEqualTo(next.ClientSize.Width - CenterSpace);
        await Assert.That((store.Load().PanelWidth, store.Load().RightPanelWidth)).IsEqualTo((WiderLeft, WiderRight));
        await Pictures.SaveAsync(next, $"sidebar-narrow-{choice}");

        next.Width = OriginalWidth;
        await Wait.UntilAsync(() => Dispatcher.UIThread.Invoke(() => next.ClientSize.Width >= OriginalWidth));
        next.UpdateLayout();
        await CheckWidthsAsync(next, WiderLeft, WiderRight);
        await Pictures.SaveAsync(next, $"sidebar-restored-{choice}");
        Drag(next, next.LeftGrip, -PastEdge);
        Drag(next, next.RightGrip, PastEdge);
        await Assert.That((restored.Panel.Width, restored.RightPanel.Width)).IsEqualTo((MinLeft, MinRight));
        await CheckWidthsAsync(next, MinLeft, MinRight);
        await Assert.That((store.Load().PanelWidth, store.Load().RightPanelWidth)).IsEqualTo((MinLeft, MinRight));
        next.Close();
    });

    /// <summary>Checks the split lengths and the actual rendered panes.</summary>
    /// <param name="window">The visible window.</param>
    /// <param name="left">The expected left width.</param>
    /// <param name="right">The expected right width.</param>
    /// <returns>The assertions.</returns>
    private static async Task CheckWidthsAsync(MainWindow window, double left, double right)
    {
        window.UpdateLayout();
        await Assert.That(window.Side.OpenPaneLength).IsEqualTo(left);
        await Assert.That(window.RightSide.OpenPaneLength).IsEqualTo(right);
        var tasks = window.FindControl<SideView>("Wide")!;
        var details = (Control)window.RightSide.Pane!;

        // SplitView animates the initial pane layout when restoring a saved width.
        await Wait.UntilAsync(() => Dispatcher.UIThread.Invoke(() => Math.Abs(tasks.Bounds.Width - left) <= 1 && Math.Abs(details.Bounds.Width - right) <= 1));
        await Assert.That(Math.Abs(tasks.Bounds.Width - left)).IsLessThanOrEqualTo(1D);
        await Assert.That(Math.Abs(details.Bounds.Width - right)).IsLessThanOrEqualTo(1D);
    }

    /// <summary>Drags a resize handle through the normal pointer input path.</summary>
    /// <param name="window">The visible window.</param>
    /// <param name="grip">The handle.</param>
    /// <param name="distance">The horizontal movement.</param>
    private static void Drag(MainWindow window, Thumb grip, double distance)
    {
        window.UpdateLayout();
        var point = grip.TranslatePoint(grip.Bounds.WithX(0).WithY(0).Center, window)!.Value;
        var end = point + new Vector(distance, 0);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        const int halves = 2;

        // Multiple pointer updates can arrive before the grip is arranged at its new position.
        window.MouseMove(point + new Vector(distance / halves / halves, 0));
        window.MouseMove(point + new Vector(distance / halves, 0));
        window.UpdateLayout();
        window.MouseMove(end);
        window.UpdateLayout();
        window.MouseUp(end, MouseButton.Left);
        window.UpdateLayout();
    }

    /// <summary>Creates a master that uses the temporary settings store.</summary>
    /// <param name="store">The settings store.</param>
    /// <param name="node">The local test node.</param>
    /// <param name="themes">The theme service.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
}
