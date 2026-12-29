// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Desktop;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Automation;
using AgentGrid.App.Services.Browsing;
using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Renders the first thirteen Master dialogs and their sections with isolated data.</summary>
[NotInParallel]
internal sealed class DialogFirstTests
{
    /// <summary>Visits every dialog from account selection through guest moderation.</summary>
    /// <param name="theme">The application theme.</param>
    /// <returns>The rendered dialog audit.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RenderFirstDialogs(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, theme);
        var project = new ProjectInfo(Guid.NewGuid(), "Audit checkout", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, new() { Theme = theme, Projects = [project], ProjectId = project.Id }, themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady && main.Projects.Selected is not null);
        await Assert.That(Application.Current!.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
        var suffix = theme.ToString().ToLowerInvariant();
        await RenderAsync(new AccountWindow(main), $"account-{suffix}");
        var automation = new AutomationCoordinator(folder.Path, main, main, new ManualTime());
        await RenderAsync(new AutomationWindow(automation), $"automation-{suffix}");
        await RenderAsync(new BotWindow(main), $"bot-{suffix}");
        var profiles = new BrowserProfiles(folder.Path);
        await RenderAsync(new BrowserProfilesWindow(profiles, profiles.Create("Audit browser")), $"browser-profiles-{suffix}");
        using var handler = new ChannelHandler(static _ => "{}");
        using var client = handler.CreateClient();
        await RenderChannelsAsync(new(main, client), suffix);
        var cli = main.Programs(node.Settings.Id, repository.Root)!;
        await Assert.That(cli).IsNotNull();
        await RenderAsync(new CliWindow(cli), $"cli-{suffix}");
        var desktop = new DesktopViewModel(new AuditDesktop(), [], static (_, _) => { });
        await RenderAsync(new DesktopWindow(desktop), $"desktop-{suffix}");
        var diagnostics = new DiagnosticsViewModel(static () => [], new(TimeProvider.System), static _ => false, static _ => Task.FromResult(false));
        await RenderAsync(new DiagnosticsWindow(diagnostics), $"diagnostics-{suffix}");
        await RenderAsync(new FleetWindow(main.OpenFleet()), $"fleet-{suffix}");
        var forge = new ForgeManager(
            static _ => Task.FromResult(new ProjectAnswer { Forge = new(false, "example.test", "audit/repository", "fixture", "https://example.test/audit/repository") }),
            static _ => { });
        await RenderAsync(new ForgeWindow(forge, "Fixture checkout"), $"forge-{suffix}", () => !forge.Busy);
        var generation = new GenerationViewModel(GenerationPurpose.Title, "Review the audit layout", null, static _ => { }, static (_, _) => Task.FromResult("Audit layout review"));
        generation.Prepare();
        await RenderAsync(new GenerationWindow(generation), $"generation-{suffix}");
        var review = main.ReviewGit(main.Projects.Selected);
        await RenderAsync(new GitReviewWindow(review), $"git-review-{suffix}", () => !review.Busy);
        var guest = new GuestReviewViewModel(static () => null, static _ => false, static (_, _, _) => Task.FromResult(false));
        guest.Pending.Add(new(Guid.NewGuid(), "Review the proposed layout", "review.txt", "Fixture guest attachment"u8.ToArray()));
        await RenderAsync(new GuestWindow(guest), $"guest-{suffix}");
        await Assert.That(node.Driver.Requests).IsEmpty();
    });

    /// <summary>Captures every connector account's independent editor.</summary>
    /// <param name="window">The real connector dialog.</param>
    /// <param name="suffix">Theme suffix.</param>
    /// <returns>The connector captures.</returns>
    private static async Task RenderChannelsAsync(ChannelWindow window, string suffix)
    {
        window.Show();
        try
        {
            var services = window.FindControl<ListBox>("Services")!;
            for (var index = 0; index < services.ItemCount; index++)
            {
                services.SelectedIndex = index;
                await CaptureSectionsAsync(window, $"channels-{index}-{suffix}");
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Owns a dialog until its layout and each tab have been captured.</summary>
    /// <param name="window">The real view.</param>
    /// <param name="name">Artifact name without the audit prefix.</param>
    /// <param name="ready">Optional asynchronous model readiness.</param>
    /// <returns>The dialog lifetime.</returns>
    private static async Task RenderAsync(Window window, string name, Func<bool>? ready = null)
    {
        window.Show();
        try
        {
            if (ready is not null)
            {
                await Wait.UntilAsync(ready);
            }

            await CaptureSectionsAsync(window, name);
        }
        finally
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.SetResult();
            window.Close();
            await Wait.UntilAsync(() => closed.Task.IsCompleted);
        }
    }

    /// <summary>Visits tab controls through the public logical control tree.</summary>
    /// <param name="window">Visible dialog.</param>
    /// <param name="name">Artifact name.</param>
    /// <returns>The rendered sections.</returns>
    private static async Task CaptureSectionsAsync(Window window, string name)
    {
        window.UpdateLayout();
        await Assert.That(window.IsVisible).IsTrue();
        await Pictures.SaveAsync(window, $"audit-{name}");
        await Pictures.CheckDismissalAsync(window);
        List<TabControl> sections = [];
        foreach (var control in window.GetLogicalDescendants())
        {
            if (control is TabControl tabs)
            {
                sections.Add(tabs);
            }
        }

        for (var section = 0; section < sections.Count; section++)
        {
            var tabs = sections[section];
            for (var index = 0; index < tabs.ItemCount; index++)
            {
                tabs.SelectedIndex = index;
                window.UpdateLayout();
                await Assert.That(tabs.SelectedIndex).IsEqualTo(index);
                await Pictures.SaveAsync(window, $"audit-{name}-section-{section}-tab-{index}");
            }
        }
    }

    /// <summary>Provides no native windows and forbids capture or invocation.</summary>
    private sealed class AuditDesktop : IDesktopService
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<DesktopTarget[]> ListAsync(CancellationToken token) => Task.FromResult<DesktopTarget[]>([]);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<DesktopCapture> CaptureAsync(DesktopTarget target, CancellationToken token) =>
            Task.FromException<DesktopCapture>(new InvalidOperationException("Audit does not capture native windows."));

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task InvokeAsync(DesktopCapture capture, int id, CancellationToken token) => Task.FromException(new InvalidOperationException("Audit does not invoke native controls."));
    }
}
