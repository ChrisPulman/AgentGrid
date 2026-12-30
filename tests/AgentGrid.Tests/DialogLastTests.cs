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
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Renders the final group of Master dialogs without starting their optional tools.</summary>
[NotInParallel]
internal sealed class DialogLastTests
{
    /// <summary>Number of terminal panes in the split review.</summary>
    private const int SplitPanes = 2;

    /// <summary>Compact audit width.</summary>
    private const int CompactWidth = 900;

    /// <summary>Compact audit height.</summary>
    private const int CompactHeight = 650;

    /// <summary>Opens every assigned dialog and each available tab using an isolated scripted host.</summary>
    /// <param name="theme">The requested theme.</param>
    /// <returns>The rendered dialog checks.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RenderFinalDialogs(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, theme);
        var project = new ProjectInfo(Guid.NewGuid(), "UX audit project", string.Empty, [new(node.Settings.Id, folder.Path)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Theme = theme, Projects = [project], ProjectId = project.Id, FindsUpdates = false, UpdatesHosts = false });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.OnlineNodes().Count == 1);
        await Assert.That(Application.Current!.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);

        await CaptureAsync(new SecretRequestWindow(project), "secret-request", static async window =>
        {
            window.FindControl<TextBox>("AliasBox")!.Text = "DOCUMENTATION";
            window.FindControl<Expander>("OwnerSetup")!.IsExpanded = true;
            await SaveViewAsync(window, "audit-secret-request-owner-setup");
        });
        await CaptureAsync(new ServicesWindow(new ServicesViewModel(main.Services)), "services");
        await CaptureAsync(new SharedToolsWindow(new SharedToolsViewModel(main)), "shared-tools");
        await CaptureAsync(new TeamsWindow(main.Teams), "teams");

        var terminalModel = new TerminalViewModel(main.Hosts[0].Link, folder.Path, static _ => { });
        await CaptureAsync(new TerminalWindow(terminalModel), "terminal", async window =>
        {
            terminalModel.AddPane();
            await Assert.That(terminalModel.Panes.Count).IsEqualTo(SplitPanes);
            await SaveViewAsync(window, "audit-terminal-split");
            await VerifySplitLayoutAsync(window);
        });
        await CaptureAsync(new TestDevicesWindow(new TestDevicesViewModel([], static (_, _) => { })), "test-devices");
        await CaptureAsync(new TrackerWindow(main, project), "tracker", static async window =>
        {
            var services = window.FindControl<ComboBox>("Services")!;
            for (var index = 0; index < services.ItemCount; index++)
            {
                services.SelectedIndex = index;
                window.UpdateLayout();
                await SaveViewAsync(window, $"audit-tracker-service-{index}");
            }
        });
        await CaptureAsync(new UpdateWindow(main), "update");
        using (var voice = new VoiceViewModel("Review task audio", true))
        {
            await CaptureAsync(new VoiceWindow(voice), nameof(voice));
        }

        main.StartWorkflows();
        await Assert.That(main.Workflows).IsNotNull();
        await CaptureAsync(new WorkflowWindow(main.Workflows!, main), "workflow");
        await CaptureAsync(new WorkspaceBrowserWindow(new WorkspaceBrowserViewModel(folder.Path)), "workspace-browser", ReviewBrowserAsync);
        await CaptureAsync(new WorktreeWindow(main.ManageWorktrees(main.Projects.Selected)), "worktree");
        await Assert.That(node.Driver.Requests.Count).IsZero();
    });

    /// <summary>Verifies each split pane has a reachable controls menu at minimum size.</summary>
    /// <param name="window">Project terminal with two panes.</param>
    /// <returns>The layout checks.</returns>
    private static async Task VerifySplitLayoutAsync(Window window)
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await SaveViewAsync(window, "audit-terminal-minimum");
        var count = 0;
        foreach (var child in window.GetVisualDescendants())
        {
            if (child is not Button { Content: "Terminal controls", IsEffectivelyVisible: true, Flyout: Flyout } button)
            {
                continue;
            }

            var pane = button.FindAncestorOfType<TerminalPaneView>()!;
            var output = pane.FindControl<TextBox>("TerminalOutput")!;
            var point = button.TranslatePoint(default, pane)!.Value;
            var outputBottom = output.TranslatePoint(new(0, output.Bounds.Height), pane)!.Value.Y;
            await Assert.That(outputBottom <= point.Y).IsTrue();
            await Assert.That(point.Y >= 0 && point.Y + button.Bounds.Height <= pane.Bounds.Height).IsTrue();
            await Assert.That(point.X >= 0 && point.X + button.Bounds.Width <= pane.Bounds.Width).IsTrue();
            await Assert.That(button.DataContext).IsSameReferenceAs(pane.DataContext);
            count++;
        }

        await Assert.That(count).IsEqualTo(SplitPanes);
    }

    /// <summary>Includes the rendered theme so captures from both cases are retained.</summary>
    /// <param name="window">The visible dialog.</param>
    /// <param name="name">The view being exercised.</param>
    /// <returns>The rendered frame check.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task SaveViewAsync(Window window, string name) =>
        Pictures.SaveAsync(window, $"{name}-{window.ActualThemeVariant}");

    /// <summary>Reviews optional browser panels and a cancellable confirmation without launching Chromium.</summary>
    /// <param name="window">The browser review window.</param>
    /// <returns>The rendered browser panels.</returns>
    private static async Task ReviewBrowserAsync(Window window)
    {
        window.FindControl<ToggleButton>("BrowserTools")!.IsChecked = true;
        window.FindControl<ToggleButton>("BrowserSettingsToggle")!.IsChecked = true;
        await SaveViewAsync(window, "audit-workspace-browser-settings");
        await CaptureTabsAsync(window, "workspace-browser-tools");
        var confirmation = ((WorkspaceBrowserWindow)window).ConfirmAsync("Review browser action", "Confirm the action for this isolated audit workspace.", "Continue");
        await Wait.UntilAsync(() => window.OwnedWindows.Count > 0);
        var dialog = window.OwnedWindows[0];
        await SaveViewAsync(dialog, "audit-browser-confirm");
        dialog.Close();
        await Assert.That(await confirmation).IsFalse();
    }

    /// <summary>Captures the normal window, its tabs, and a constrained review size.</summary>
    /// <param name="window">The real application window.</param>
    /// <param name="name">Stable screenshot name.</param>
    /// <param name="review">Optional safe panel expansion.</param>
    /// <returns>The render checks.</returns>
    private static async Task CaptureAsync(Window window, string name, Func<Window, Task>? review = null)
    {
        window.Show();
        try
        {
            window.UpdateLayout();
            await Assert.That(window.IsVisible).IsTrue();
            await SaveViewAsync(window, $"audit-{name}");
            await Pictures.CheckDismissalAsync(window);
            await CaptureTabsAsync(window, name);
            if (review is not null)
            {
                await review(window);
            }

            window.SizeToContent = SizeToContent.Manual;
            window.Width = Math.Max(window.MinWidth, Math.Min(window.Width, CompactWidth));
            window.Height = Math.Max(window.MinHeight, Math.Min(window.Height, CompactHeight));
            window.UpdateLayout();
            await SaveViewAsync(window, $"audit-{name}-compact");
        }
        finally
        {
            window.Close();
            await Wait.UntilAsync(() => !window.IsVisible);
        }
    }

    /// <summary>Visits each real tab through its public selection property.</summary>
    /// <param name="window">The rendered owner.</param>
    /// <param name="name">Stable screenshot name.</param>
    /// <returns>The tab render checks.</returns>
    private static async Task CaptureTabsAsync(Window window, string name)
    {
        List<TabControl> tabs = [];
        foreach (var control in window.GetVisualDescendants())
        {
            if (control is TabControl tab)
            {
                tabs.Add(tab);
            }
        }

        for (var section = 0; section < tabs.Count; section++)
        {
            for (var index = 0; index < tabs[section].ItemCount; index++)
            {
                tabs[section].SelectedIndex = index;
                window.UpdateLayout();
                await Assert.That(tabs[section].SelectedIndex).IsEqualTo(index);
                await SaveViewAsync(window, $"audit-{name}-tabs-{section}-{index}");
            }
        }
    }
}
