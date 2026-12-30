// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;

namespace AgentGrid.Tests;

/// <summary>Checks that workspace browser controls expose explicit owner choices without launching a browser.</summary>
[NotInParallel]
internal sealed class WorkspaceBrowserWindowTests
{
    /// <summary>Dismissal retains the active identity and never silently switches to a different saved account.</summary>
    /// <returns>The dialog and profile checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelKeepsCurrentBrowserAccount() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var model = new WorkspaceBrowserViewModel(folder.Path);
        var first = model.Profiles.Create("Personal");
        var work = model.Profiles.Create("Work");
        model.UseProfile(work);
        var window = new WorkspaceBrowserWindow(model);
        window.Show();
        try
        {
            var profiles = window.FindControl<Button>("BrowserProfiles")!;
            profiles.RaiseEvent(new(Button.ClickEvent));
            var picker = (BrowserProfilesWindow)window.OwnedWindows[0];
            picker.Cancel(null, new());
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Profile?.Id).IsEqualTo(work.Id);
            profiles.RaiseEvent(new(Button.ClickEvent));
            window.OwnedWindows[0].Close();
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.Profile?.Id).IsEqualTo(work.Id);
            model.Profiles.Delete(work);
            model.UseProfile(null);
            await Assert.That(model.Profile).IsNull();
            await using var reopened = new WorkspaceBrowserViewModel(folder.Path);
            await Assert.That(reopened.Profile?.Id).IsEqualTo(first.Id);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A viewport choice made before launch survives opening a fresh workspace controller.</summary>
    /// <returns>The persisted dimensions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FirstViewportIsSavedBeforeNavigation() => HeadlessApp.RunAsync(static async () =>
    {
        const int MobileWidth = 390;
        const int MobileHeight = 844;
        using var folder = new TestFolder();
        await using var model = new WorkspaceBrowserViewModel(folder.Path);
        await Assert.That(model.Profile).IsNull();
        await model.ResizeAsync(MobileWidth, MobileHeight);
        await Assert.That(model.Running).IsFalse();
        await using var reopened = new WorkspaceBrowserViewModel(folder.Path);
        await Assert.That(reopened.Width).IsEqualTo(MobileWidth);
        await Assert.That(reopened.Height).IsEqualTo(MobileHeight);
        await Assert.That(reopened.Profiles.List().Length).IsEqualTo(1);
    });

    /// <summary>The idle window explains isolation and keeps optional panels closed.</summary>
    /// <returns>The headless UI test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StartsWithPrivateWelcomeAndOptionalTools() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var model = new WorkspaceBrowserViewModel(folder.Path);
        var window = new WorkspaceBrowserWindow(model);
        window.Show();
        try
        {
            window.UpdateLayout();
            await Assert.That(window.FindControl<StackPanel>("BrowserWelcome")!.IsVisible).IsTrue();
            await Assert.That(window.FindControl<Border>("BrowserApproval")!.IsVisible).IsFalse();
            var tools = window.FindControl<Border>("BrowserDevTools")!;
            await Assert.That(tools.IsVisible).IsFalse();
            await Assert.That(window.FindControl<Border>("BrowserSettings")!.IsVisible).IsFalse();
            await Assert.That(window.FindControl<CheckBox>("BrowserHandleLinks")!.IsChecked).IsFalse();
            await Assert.That(model.Running).IsFalse();
            window.FindControl<ToggleButton>("BrowserTools")!.IsChecked = true;
            await Assert.That(tools.IsVisible).IsTrue();
            await Assert.That(window.FindControl<TextBox>("BrowserConsole")!.IsReadOnly).IsTrue();
            await Assert.That(window.FindControl<TextBox>("BrowserNetwork")!.IsReadOnly).IsTrue();
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.FindControl<ToggleButton>("BrowserSettingsToggle")!.IsChecked = true;
            await Pictures.SaveAsync(window, "browser-compact-tools");
            var display = window.FindControl<Panel>("BrowserDisplay")!;
            var status = window.FindControl<TextBlock>("BrowserStatus")!;
            await Assert.That(display.Bounds.Height).IsGreaterThan(0);
            await Assert.That(tools.Bounds.Height).IsGreaterThan(0);
            var bottom = tools.TranslatePoint(new(0, tools.Bounds.Height), window)!.Value.Y;
            await Assert.That(bottom <= status.TranslatePoint(default, window)!.Value.Y).IsTrue();
            window.FindControl<Expander>("BrowserAgentControl")!.IsExpanded = true;
            model.Address = "https://example.org/inspect";
            await model.GoAsync();
            await Pictures.SaveAsync(window, "browser-compact-approval");
            var approval = window.FindControl<Border>("BrowserApproval")!;
            var permissions = window.FindControl<ScrollViewer>("BrowserPermissions")!;
            var top = approval.TranslatePoint(default, permissions)!.Value.Y;
            await Assert.That(top >= 0 && top + approval.Bounds.Height <= permissions.Bounds.Height).IsTrue();
            await Assert.That(model.Running).IsFalse();
        }
        finally
        {
            window.Close();
            await model.DisposeAsync();
        }
    });

    /// <summary>Changing the address invalidates a pending approval before any process starts.</summary>
    /// <returns>The scope checks.</returns>
    [Test]
    internal async Task EditedDestinationRequiresFreshReview()
    {
        using var folder = new TestFolder();
        await using var model = new WorkspaceBrowserViewModel(folder.Path);
        model.Address = "https://example.org:8443/one";
        await model.GoAsync();
        await Assert.That(model.PendingOrigin).IsEqualTo("https://example.org:8443");
        model.Address = "https://example.org:8443/two";
        await Assert.That(model.NeedsApproval).IsFalse();
        await model.ApproveAsync();
        await Assert.That(model.Running).IsFalse();
        model.Address = "http://example.org/";
        await model.NewTabAsync();
        await Assert.That(model.NeedsApproval).IsFalse();
        model.Address = "https://user@example.org/";
        await model.NewTabAsync();
        await Assert.That(model.NeedsApproval).IsFalse();
        await Assert.That(model.Running).IsFalse();
    }

    /// <summary>Unsupported addresses cannot start Chromium and workspace link handling requires opt-in.</summary>
    /// <returns>The headless UI test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsLocalFilesAndPersistsExplicitLinkChoice() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var model = new WorkspaceBrowserViewModel(folder.Path);
        var window = new WorkspaceBrowserWindow(model);
        window.Show();
        try
        {
            window.FindControl<ToggleButton>("BrowserSettingsToggle")!.IsChecked = true;
            window.FindControl<CheckBox>("BrowserHandleLinks")!.IsChecked = true;
            await Assert.That(model.HandleLinks).IsTrue();
            model.Address = "file:///private-workspace.txt";
            await model.GoAsync();
            await Assert.That(model.Running).IsFalse();
            await Assert.That(model.NeedsApproval).IsFalse();
            await Assert.That(model.Tabs).IsEmpty();
            await Assert.That(window.FindControl<Button>("BrowserStop")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("BrowserProfiles")!.IsEnabled).IsTrue();
            window.FindControl<Button>("BrowserReload")!.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(model.Running).IsFalse();
        }
        finally
        {
            window.Close();
            await model.DisposeAsync();
        }
    });
}
