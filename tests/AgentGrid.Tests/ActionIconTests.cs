// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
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
}
