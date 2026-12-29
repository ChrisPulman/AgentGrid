// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the shared project tool window against a paired local host.</summary>
[NotInParallel]
internal sealed class SharedToolsWindowTests
{
    /// <summary>Reviews and manages a skill through the window's actual buttons.</summary>
    /// <returns>The headless interaction and rendering checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SkillLifecycleAtMinimumSize() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var project = new ProjectInfo(Guid.NewGuid(), "Shared tools", string.Empty, []);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.OnlineNodes().Count == 1);
        var model = new SharedToolsViewModel(main);
        var window = new SharedToolsWindow(model);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            await CheckActionsAsync(window, model);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Verifies the actions and their effects on the selected host.</summary>
    /// <param name="window">Shared tool controls.</param>
    /// <param name="model">Project tool session.</param>
    /// <returns>The checks against the host.</returns>
    private static async Task CheckActionsAsync(SharedToolsWindow window, SharedToolsViewModel model)
    {
        var install = window.InstallButton.ContentTemplate?.Build(window.InstallButton.Content) as PathIcon;
        var update = window.UpdateButton.ContentTemplate?.Build(window.UpdateButton.Content) as PathIcon;
        await Assert.That(install?.Data).IsNotNull();
        await Assert.That(update?.Data).IsNotNull();
        await Assert.That(ReferenceEquals(install!.Data, update!.Data)).IsFalse();
        await Assert.That(model.ProjectName).IsEqualTo("Shared tools");
        await Assert.That(window.RefreshButton.IsEnabled).IsFalse();
        await Assert.That(window.UpdateButton.IsEnabled).IsFalse();
        model.Host = model.Hosts[0];
        window.RefreshButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.Contains("Project tools loaded", StringComparison.Ordinal));
        await Assert.That(model.Items).IsEmpty();

        model.Name = "review-skill";
        model.Version = "1";
        model.Skill = "# Review\nCheck the change.";
        window.TestButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.Contains("Test passed", StringComparison.Ordinal));
        await Assert.That(model.Items).IsEmpty();
        window.InstallButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.StartsWith("Installed.", StringComparison.Ordinal));
        await Assert.That(model.Items).HasSingleItem();
        var first = model.Items[0];
        await Assert.That(first.Version).IsEqualTo("1");
        await Assert.That(first.Revision).IsNotEqualTo(Guid.Empty);

        model.Selected = first;
        await Assert.That(window.UpdateButton.IsEnabled).IsTrue();
        model.Version = "2";
        model.Skill = "# Review\nCheck the updated change.";
        window.UpdateButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.StartsWith("Updated.", StringComparison.Ordinal));
        var second = model.Items[0];
        await Assert.That(second.Version).IsEqualTo("2");
        await Assert.That(second.Revision).IsNotEqualTo(first.Revision);

        model.Selected = second;
        await VerifyEditorAsync(window);
        window.RollbackButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.StartsWith("Restored", StringComparison.Ordinal));
        var restored = model.Items[0];
        await Assert.That(restored.Version).IsEqualTo("1");
        await Assert.That(restored.Skill).IsEqualTo(first.Skill);
        await Assert.That(restored.Revision).IsNotEqualTo(second.Revision);

        model.Selected = restored;
        window.NewButton.RaiseEvent(new(Button.ClickEvent));
        await Assert.That(model.Selected).IsNull();
        await Assert.That(model.Name).IsEmpty();
        model.Selected = restored;
        window.RemoveButton.RaiseEvent(new(Button.ClickEvent));
        await Wait.UntilAsync(() => !model.Busy && model.Status.StartsWith("Removed", StringComparison.Ordinal));
        await Assert.That(model.Items).IsEmpty();
        await Assert.That(window.RollbackButton.IsEnabled).IsFalse();
    }

    /// <summary>Checks that the actions remain below the scrolling editor at minimum size.</summary>
    /// <param name="window">The populated tool window.</param>
    /// <returns>The layout checks.</returns>
    private static async Task VerifyEditorAsync(SharedToolsWindow window)
    {
        window.UpdateLayout();
        var editor = window.EditorScroll;
        var bottom = editor.TranslatePoint(new(0, editor.Bounds.Height), window)!.Value.Y;
        await Assert.That(editor.Extent.Height).IsGreaterThan(editor.Viewport.Height);
        var initial = window.UpdateButton.TranslatePoint(default, window)!.Value.Y;
        await Assert.That(initial).IsGreaterThanOrEqualTo(bottom);
        window.EditorScroll.ScrollToEnd();
        window.UpdateLayout();
        await Assert.That(editor.Offset.Y).IsGreaterThan(0);
        await Assert.That(window.UpdateButton.TranslatePoint(default, window)!.Value.Y).IsEqualTo(initial);
        await Assert.That(initial + window.UpdateButton.Bounds.Height).IsLessThan(window.Bounds.Height);
        await Pictures.SaveAsync(window, "shared-tools-minimum");
    }
}
