// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks action semantics across captioned and compact controls.</summary>
[NotInParallel]
internal sealed class ActionIconTests
{
    /// <summary>Both first-run pages lead to setup and give way to node settings as accounts change.</summary>
    /// <returns>The rendered navigation and binding checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EmptyNodePagesLeadToSetup() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var view = new SettingsView { DataContext = main };
        const int WindowWidth = 900;
        const int WindowHeight = 600;
        const string Setup = "Set up a node";
        var window = new Window { Width = WindowWidth, Height = WindowHeight, Content = view };
        window.Show();
        try
        {
            var tabs = view.FindControl<TabControl>("Sections")!;
            const int ExpectedPages = 2;
            var checkedPages = 0;
            foreach (var item in tabs.Items)
            {
                if (item is not TabItem { Header: "Nodes" or "Orchestrators" } tab)
                {
                    continue;
                }

                checkedPages++;
                tabs.SelectedItem = tab;
                await Pictures.SaveAsync(window, $"empty-{tab.Header}");
                var setup = Visible<Button>(view, Setup)!;
                await Assert.That(setup.Focusable && setup.IsEffectivelyEnabled).IsTrue();
                setup.Command!.Execute(null);
                window.UpdateLayout();
                await Assert.That(((TabItem)tabs.SelectedItem!).Header as string).IsEqualTo("Computers");
                var cloud = Visible<Button>(view, "Pair a cloud computer")!;
                await Assert.That(Visible<TextBlock>(cloud)?.Text == cloud.Content as string).IsTrue();
            }

            await Assert.That(checkedPages).IsEqualTo(ExpectedPages);
            var node = new NodeViewModel(Guid.NewGuid(), new("worker", AgentKind.Codex, "Codex", "1", string.Empty, [], default), null, static () => { });
            var other = new NodeViewModel(Guid.NewGuid(), new("other", AgentKind.Claude, "Claude Code", "2", string.Empty, [], default), null, static () => { }) { HostName = "Studio" };
            main.Settings.SetNodes([node, other]);
            main.Settings.Show(node);
            window.UpdateLayout();
            await Assert.That(Visible<NodeSettingsView>(view) is not null).IsTrue();
            await CheckNodeLayoutAsync(window, view, node, other);
            await Assert.That(Visible<Button>(view, Setup) is not null).IsFalse();
            main.Settings.SetNodes([]);
            window.UpdateLayout();
            await Assert.That(Visible<Button>(view, Setup) is not null).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Project utilities stay in a collapsed group while common actions retain readable labels.</summary>
    /// <returns>The layout and keyboard checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectUtilitiesAreGrouped() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var project = new ProjectViewModel(new(Guid.NewGuid(), "Example", string.Empty, []), main, static () => { });
        var view = new ProjectView { DataContext = project };
        const int PanelWidth = 350;
        const int PanelHeight = 520;
        const int ActionCount = 3;
        var window = new Window { Width = PanelWidth, Height = PanelHeight, Content = view };
        window.Show();
        try
        {
            var actions = view.FindControl<WrapPanel>("ProjectQuickActions")!;
            var tools = view.FindControl<Expander>("ProjectTools")!;
            await Assert.That(tools.IsExpanded).IsFalse();
            await Assert.That(actions.Children.Count).IsEqualTo(ActionCount);
            foreach (var child in actions.Children)
            {
                var button = (Button)child;
                await Assert.That(button.Focusable && button.IsEffectivelyVisible).IsTrue();
                await Assert.That(button.Content as string).IsNotNull();
                await Assert.That(button.ContentTemplate).IsNull();
                await Assert.That(ToolTip.GetTip(button)).IsNotNull();
            }

            await Pictures.SaveAsync(window, "project-compact-actions");
            tools.IsExpanded = true;
            await Pictures.SaveAsync(window, "project-tools-expanded");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Action replacements keep both the label and the visual template in sync.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CommandChanges() => HeadlessApp.RunAsync(static async () =>
    {
        var button = ButtonPresentation.Create("Record", "Glyph-record");
        var template = button.ContentTemplate;
        await Assert.That(template).IsNotNull();
        const string stop = "Stop recording";
        ButtonPresentation.Set(button, stop, "Glyph-stop-circle");
        await Assert.That(button.ContentTemplate).IsNotNull();
        await Assert.That(ReferenceEquals(template, button.ContentTemplate)).IsFalse();
        await Assert.That(AutomationProperties.GetName(button)).IsEqualTo(stop);
        await Assert.That(ToolTip.GetTip(button) as string).IsEqualTo(stop);
    });

    /// <summary>Project sync and merge actions each carry their own labelled symbol.</summary>
    /// <returns>The rendered template checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectActionsAreDistinct() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var view = new ProjectView { DataContext = main.Projects.Selected };
        var symbols = new HashSet<object>();
        foreach (var button in new[] { view.FetchButton, view.PullButton, view.PushButton, view.FinishMergeButton, view.AbortMergeButton })
        {
            var name = AutomationProperties.GetName(button);
            await Assert.That(string.IsNullOrWhiteSpace(name)).IsFalse();
            await Assert.That(ToolTip.GetTip(button) as string).IsEqualTo(name);
            var caption = button.ContentTemplate?.Build(button.Content) as StackPanel;
            await Assert.That(caption).IsNotNull();
            var icon = caption!.Children[0] as PathIcon;
            await Assert.That(icon?.Data).IsNotNull();
            await Assert.That(symbols.Add(icon!.Data!)).IsTrue().Because(name!);
        }
    });

    /// <summary>A release is discoverable with one entry in each navigation mode and all update controls are named.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SingleUpdateDestination() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        main.Release.Source = new(
            folder.Path,
            static (_, _) => Task.FromResult<Uri?>(new($"https://github.com/ChrisPulman/AgentGrid/releases/tag/v{TestPublisher.Newer}")),
            static (_, _) => throw new InvalidOperationException(),
            UpdateTrust.BuiltIn);
        await main.Release.CheckAsync();
        await Assert.That(main.HasUpdate).IsTrue();
        var side = new SideView { DataContext = main }.FindControl<Button>("UpdatesButton")!;
        var rail = new RailView { DataContext = main }.FindControl<Button>("UpdatesButton")!;
        foreach (var entry in new[] { side, rail })
        {
            await Assert.That(entry.IsVisible).IsTrue();
            await Assert.That(AutomationProperties.GetName(entry)).IsEqualTo(main.UpdateLabel);
            await Assert.That(ToolTip.GetTip(entry)).IsNotNull();
        }

        var center = new UpdateWindow(main);
        center.Show();
        try
        {
            await Pictures.SaveAsync(center, "update-review");
            foreach (var item in center.GetVisualDescendants())
            {
                if (item is not Button { IsEffectivelyVisible: true, Content: PathIcon } button)
                {
                    continue;
                }

                await Assert.That(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button))).IsFalse();
                await Assert.That(ToolTip.GetTip(button)).IsNotNull();
            }

            main.Release.Postpone();
            await Assert.That(main.HasUpdate).IsFalse();
            await Assert.That(side.IsVisible).IsFalse();
            await Assert.That(rail.IsVisible).IsFalse();
            await Assert.That(main.Release.IsNewer).IsTrue();
        }
        finally
        {
            center.Close();
        }
    });

    /// <summary>Checks editor fit and selection when the node list moves above the editor.</summary>
    /// <param name="window">Settings window.</param>
    /// <param name="view">The active settings view.</param>
    /// <param name="node">Initial selection.</param>
    /// <param name="other">Another host.</param>
    /// <returns>The rendering check.</returns>
    private static async Task CheckNodeLayoutAsync(Window window, SettingsView view, NodeViewModel node, NodeViewModel other)
    {
        const int Wide = 1340;
        var narrow = window.Width;
        await Pictures.SaveAsync(window, "nodes-compact");
        await Assert.That(view.NodePicker.IsEffectivelyVisible).IsTrue();
        await Assert.That(view.NodeList.IsEffectivelyVisible).IsFalse();
        await Assert.That(view.NodeEditor.Bounds.Width).IsLessThanOrEqualTo(view.NodeViewport.Viewport.Width);
        await Assert.That(view.NodeEditor.Bounds.Width).IsGreaterThan(0);
        await Assert.That(view.NodeEditor.Bounds.Width).IsEqualTo(view.NodePicker.Bounds.Width);
        await Assert.That(node.FullName).IsEqualTo("Codex");
        await Assert.That(other.FullName).IsEqualTo("Claude Code on Studio");
        view.NodePicker.SelectedItem = other;
        window.Width = Wide;
        window.UpdateLayout();
        await Pictures.SaveAsync(window, "nodes-wide");
        await Assert.That(view.NodeList.IsEffectivelyVisible).IsTrue();
        await Assert.That(view.NodePicker.IsEffectivelyVisible).IsFalse();
        await Assert.That(view.NodeList.SelectedItem == other && view.NodeEditor.DataContext == other).IsTrue();
        view.NodeList.SelectedItem = node;
        window.Width = narrow;
        window.UpdateLayout();
        await Assert.That(view.NodePicker.SelectedItem == node && view.NodeEditor.DataContext == node).IsTrue();
    }

    /// <summary>Finds the visible control in the currently selected settings page.</summary>
    /// <typeparam name="T">Control type.</typeparam>
    /// <param name="parent">Root of the search.</param>
    /// <param name="name">Optional accessible name.</param>
    /// <returns>The matching control, if visible.</returns>
    private static T? Visible<T>(Control parent, string? name = null)
        where T : Control
    {
        foreach (var item in parent.GetVisualDescendants())
        {
            if (item is T control && control.IsEffectivelyVisible && (name is null || AutomationProperties.GetName(control) == name))
            {
                return control;
            }
        }

        return null;
    }
}
