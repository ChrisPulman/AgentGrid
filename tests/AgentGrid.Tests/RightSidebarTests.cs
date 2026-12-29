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
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests folding, pinning, and restoring the right sidebar.</summary>
[NotInParallel]
internal sealed class RightSidebarTests
{
    /// <summary>Index of the memory tab.</summary>
    private const int MemoryTab = 2;

    /// <summary>The right sidebar folds, opens over the conversation, and keeps the selected tab.</summary>
    /// <param name="choice">The theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RightPanelFolds(ThemeChoice choice) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, choice);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Theme = choice });
        await using var main = CreateMain(store, node, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var side = window.FindControl<SplitView>("RightSide")!;
        var tabs = window.FindControl<TabControl>("Tabs")!;
        var rail = window.FindControl<Control>("RightRail")!;
        var pin = window.FindControl<Button>("RightPin")!;
        var expand = window.FindControl<Button>("RightExpand")!;
        window.UpdateLayout();
        await Assert.That((side.IsPaneOpen, side.PanePlacement, side.DisplayMode)).IsEqualTo((true, SplitViewPanePlacement.Right, SplitViewDisplayMode.CompactInline));
        await Assert.That((tabs.IsEffectivelyVisible, rail.IsEffectivelyVisible)).IsEqualTo((true, false));
        var heading = window.FindControl<TextBlock>("DetailsHeading")!;
        await Assert.That(heading.IsEffectivelyVisible).IsTrue();
        await Assert.That(tabs.Bounds.Top > pin.Bounds.Bottom).IsTrue();
        await Pictures.SaveAsync(window, $"right-panel-open-{choice}");

        tabs.SelectedIndex = MemoryTab;
        ClickCenter(window, pin);
        await Assert.That((main.RightPanel.IsPinned, main.RightPanel.IsOpen, side.IsPaneOpen)).IsEqualTo((false, false, false));
        await Assert.That((tabs.IsEffectivelyVisible, rail.IsEffectivelyVisible)).IsEqualTo((false, true));
        await Assert.That((heading.IsEffectivelyVisible, pin.IsEffectivelyVisible)).IsEqualTo((false, false));
        await Assert.That(expand.Focusable && window.ShowProjectTab.Focusable).IsTrue();
        await Assert.That((store.Load().IsPanelPinned, store.Load().IsRightPanelPinned)).IsEqualTo((true, false));
        await Pictures.SaveAsync(window, $"right-panel-folded-{choice}");

        ClickCenter(window, expand);
        await Assert.That((side.IsPaneOpen, side.DisplayMode, tabs.SelectedIndex)).IsEqualTo((true, SplitViewDisplayMode.CompactOverlay, MemoryTab));
        await Assert.That((tabs.IsEffectivelyVisible, rail.IsEffectivelyVisible)).IsEqualTo((true, false));
        await Pictures.SaveAsync(window, $"right-panel-overlay-{choice}");
        ClickCenter(window, window.Composer.PromptBox);
        await Assert.That((side.IsPaneOpen, main.RightPanel.IsOpen, tabs.SelectedIndex)).IsEqualTo((false, false, MemoryTab));
        await Assert.That(rail.IsEffectivelyVisible).IsTrue();
        await Pictures.SaveAsync(window, $"right-panel-dismissed-{choice}");

        ClickCenter(window, window.ShowProjectTab);
        await Assert.That(tabs.SelectedIndex).IsEqualTo(1);
        ClickCenter(window, pin);
        ClickCenter(window, window.Composer.PromptBox);
        await Assert.That((main.RightPanel.IsPinned, side.IsPaneOpen, side.DisplayMode, tabs.SelectedIndex)).IsEqualTo((true, true, SplitViewDisplayMode.CompactInline, 1));
        main.Panel.IsPinned = false;
        await Assert.That((store.Load().IsPanelPinned, store.Load().IsRightPanelPinned)).IsEqualTo((false, true));
        await Assert.That(main.RightPanel.IsOpen).IsTrue();
        window.Close();
    });

    /// <summary>Each sidebar restores its own saved pin independently.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PinsRestoreIndependently() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using (var main = CreateMain(store, node, themes))
        {
            main.RightPanel.IsPinned = false;
            await Assert.That((store.Load().IsPanelPinned, store.Load().IsRightPanelPinned)).IsEqualTo((true, false));
        }

        await using (var restored = CreateMain(store, node, themes))
        {
            await Assert.That((restored.Panel.IsPinned, restored.Panel.IsOpen, restored.RightPanel.IsPinned, restored.RightPanel.IsOpen)).IsEqualTo((true, true, false, false));
            restored.RightPanel.IsPinned = true;
            restored.Panel.IsPinned = false;
        }

        await using var next = CreateMain(store, node, themes);
        await Assert.That((next.Panel.IsPinned, next.Panel.IsOpen, next.RightPanel.IsPinned, next.RightPanel.IsOpen)).IsEqualTo((false, false, true, true));
    });

    /// <summary>Creates a master for the local test node.</summary>
    /// <param name="store">The settings store.</param>
    /// <param name="node">The node.</param>
    /// <param name="themes">The theme service.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);

    /// <summary>Clicks a control through headless input, including overlay hit testing.</summary>
    /// <param name="window">The window.</param>
    /// <param name="control">The target.</param>
    private static void ClickCenter(MainWindow window, Control control)
    {
        window.UpdateLayout();
        var point = control.TranslatePoint(control.Bounds.WithX(0).WithY(0).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }
}
