// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Plugins;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Machines;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Renders the middle alphabetical group of Master dialogs using isolated profiles and scripted operations.</summary>
[NotInParallel]
internal sealed class DialogMiddleTests
{
    /// <summary>The audit owner width.</summary>
    private const int OwnerWidth = 1000;

    /// <summary>The audit owner height.</summary>
    private const int OwnerHeight = 800;

    /// <summary>The scripted estimate cost.</summary>
    private const decimal EstimateCost = 1.25M;

    /// <summary>The scripted quote lifetime.</summary>
    private const int QuoteMinutes = 5;

    /// <summary>The offline fixture token length.</summary>
    private const int TokenLength = 32;

    /// <summary>Audits every page without granting access or launching external processes.</summary>
    /// <param name="theme">The presentation theme.</param>
    /// <returns>The rendered dialog checks.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RenderMiddleDialogs(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, theme);
        var project = new ProjectInfo(Guid.NewGuid(), "UX audit workspace", string.Empty, []);
        var settings = new MasterSettings { Theme = theme, Projects = [project], ProjectId = project.Id };
        await using var main = new MainViewModel(new(folder.Path), settings, themes, null, AvaloniaScheduler.Instance);
        var owner = new Window { Width = OwnerWidth, Height = OwnerHeight, DataContext = main };
        owner.Show();
        try
        {
            await Assert.That(owner.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
            await BasicAsync(folder, owner, main, project, theme);
            await PreviewAsync(theme);

            // The offline loopback fixture supplies host identity only; no listener or process is started.
            var saved = new SavedHost(Guid.NewGuid(), "Offline audit host", "127.0.0.1", 1, "audit-pin", new string('a', TokenLength));
            await using (var host = new HostViewModel(saved, true, new(AvaloniaScheduler.Instance, static _ => { }), AvaloniaScheduler.Instance, main))
            {
                var groups = new ProjectGroupManager(main, new(folder.Path), host, saved.Id);
                await CaptureAsync(new ProjectGroupWindow(groups), "project-group", theme);
            }

            await ReferenceAsync(theme);

            using var remote = new RemoteViewModel(
                    static (_, _, _, _) => Task.CompletedTask,
                    static (_, _) => Task.CompletedTask,
                    static () => [],
                    static _ => Task.FromResult<string[]>(["Audit Linux"]),
                    static () => ["audit-host"]);
            await CaptureAsync(new RemoteWindow(remote), nameof(remote), theme);

            await PermissionAsync(owner, main, project, theme);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Captures the access and preference dialogs.</summary>
    /// <param name="folder">The isolated profile.</param>
    /// <param name="owner">The notice owner.</param>
    /// <param name="main">The Master fixture.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="theme">The presentation theme.</param>
    /// <returns>The render checks.</returns>
    private static async Task BasicAsync(TestFolder folder, Window owner, MainViewModel main, ProjectInfo project, ThemeChoice theme)
    {
        var machine = new MachineViewModel(
                static (spec, _) => Task.FromResult(new MachineQuote(Guid.NewGuid(), spec, EstimateCost, TimeProvider.System.GetUtcNow().AddMinutes(QuoteMinutes), "Scripted audit estimate")),
                static (_, _, _) => Task.FromResult(Guid.Empty),
                static _ => Task.CompletedTask,
                static _ => Task.CompletedTask,
                static () => [],
                TimeProvider.System);
        await CaptureAsync(new MachineWindow(machine), nameof(machine), theme);

        var managed = new ManagedSettingsViewModel(
                project,
                static () => [],
                [],
                static (_, _, _, _) => Task.FromResult(new ManagedReport(false, "No connected audit host", [], [])));
        await CaptureAsync(new ManagedSettingsWindow(managed), "managed-settings", theme);
        await CaptureAsync(new McpWindow(main.Access), "mcp", theme);
        await CaptureAsync(new MobileWindow(main.Mobile), "mobile", theme);

        var notices = new NoticeWindow(owner);
        notices.Add(new("Review needed", "A scripted audit task is waiting for your decision.", static () => { }, true));
        await CaptureAsync(notices, "notice", theme);

        await CaptureAsync(new PluginsWindow(new PluginsViewModel(new PluginStore(Path.Combine(folder.Path, "audit-plugins")), static () => { })), "plugins", theme);
        var preferences = new PreferencesWindow();
        preferences.Prepare(main);
        await CaptureAsync(preferences, nameof(preferences), theme);
    }

    /// <summary>Captures text review without starting a browser.</summary>
    /// <param name="theme">The presentation theme.</param>
    /// <returns>The render checks.</returns>
    private static async Task PreviewAsync(ThemeChoice theme)
    {
        var preview = new PreviewWindow(static (_, _) => { });
        preview.Show();
        try
        {
            await Pictures.SaveAsync(preview, $"audit-preview-{theme}");
            var inspection = preview.InspectAsync("text", ["Scripted audit preview. No browser is started."u8.ToArray()], false);
            var inspectDialog = preview.OwnedWindows[0];
            try
            {
                await Pictures.SaveAsync(inspectDialog, $"audit-preview-review-{theme}");
            }
            finally
            {
                inspectDialog.Close(false);
            }

            await Assert.That(await inspection).IsFalse();
        }
        finally
        {
            preview.Close();
        }
    }

    /// <summary>Captures whole-file and line-range review.</summary>
    /// <param name="theme">The presentation theme.</param>
    /// <returns>The render checks.</returns>
    private static async Task ReferenceAsync(ThemeChoice theme)
    {
        var place = new PlaceViewModel(Guid.NewGuid(), "Scripted audit host", "/audit/project");
        var reference = new ReferencePickerViewModel(place, static command => Task.FromResult(command.Action == ProjectAction.SearchReferences
            ? new ProjectAnswer { Entries = [new("src/Audit.cs", "src/Audit.cs", false)] }
            : new ProjectAnswer { Text = "// Scripted review fixture\nreturn true;\n" }));
        var picker = new ReferencePicker(reference);
        picker.Show();
        try
        {
            await Wait.UntilAsync(() => reference.Entries.Length > 0 && !reference.IsBusy);
            reference.Selected = reference.Entries[0];
            await reference.LoadAsync();
            await Pictures.SaveAsync(picker, $"audit-reference-picker-{theme}");
            reference.WholeFile = false;
            reference.FirstLine = "2";
            reference.LastLine = "2";
            await Pictures.SaveAsync(picker, $"audit-reference-picker-range-{theme}");
            await Assert.That(reference.CanAdd).IsTrue();
        }
        finally
        {
            picker.Close();
        }
    }

    /// <summary>Captures and denies the native permission modal.</summary>
    /// <param name="owner">The modal owner.</param>
    /// <param name="main">The Master fixture.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="theme">The presentation theme.</param>
    /// <returns>The render checks.</returns>
    private static async Task PermissionAsync(Window owner, MainViewModel main, ProjectInfo project, ThemeChoice theme)
    {
        const string Request = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"read_file","arguments":{"path":"audit.txt"}}}""";
        var review = ReplyPermissionWindow.ReviewAsync(owner, main, project, "audit-server", Request, CancellationToken.None);
        var permission = (ReplyPermissionWindow)owner.OwnedWindows[0];
        try
        {
            await Pictures.SaveAsync(permission, $"audit-reply-permission-{theme}");
            await Assert.That(permission.FindControl<Button>("AllowButton")!.IsEnabled).IsFalse();
        }
        finally
        {
            permission.Close(false);
        }

        await Assert.That(await review).IsEmpty();
    }

    /// <summary>Captures every tab and the minimum supported window size.</summary>
    /// <param name="window">The real dialog.</param>
    /// <param name="name">The screenshot identifier.</param>
    /// <param name="theme">The current theme.</param>
    /// <returns>The render checks.</returns>
    private static async Task CaptureAsync(Window window, string name, ThemeChoice theme)
    {
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, $"audit-{name}-{theme}");
            await Pictures.CheckDismissalAsync(window);
            var selectors = new List<TabControl>();
            foreach (var control in window.GetVisualDescendants())
            {
                if (control is TabControl selector)
                {
                    selectors.Add(selector);
                }
            }

            foreach (var tabs in selectors)
            {
                for (var index = 0; index < tabs.ItemCount; index++)
                {
                    tabs.SelectedIndex = index;
                    await Pictures.SaveAsync(window, $"audit-{name}-{theme}-tab-{index + 1}");
                    await Assert.That(tabs.SelectedIndex).IsEqualTo(index);
                }
            }

            if (window.CanResize && window.MinWidth > 0 && window.MinHeight > 0)
            {
                window.SizeToContent = SizeToContent.Manual;
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                await Pictures.SaveAsync(window, $"audit-{name}-{theme}-minimum");
            }

            await Assert.That(window.IsVisible).IsTrue();
        }
        finally
        {
            window.Close();
        }
    }
}
