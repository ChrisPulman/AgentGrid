// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Mobile;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Mobile;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises explicit mobile access controls without showing live pairing credentials.</summary>
internal sealed class MobileMasterTests
{
    /// <summary>Reopening mobile settings must preserve the current editor and ticket.</summary>
    /// <returns>The settings checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SinglePairingEditor() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var side = new SettingsView { DataContext = main };
        var owner = new Window { Content = side };
        owner.Show();
        try
        {
            var button = side.FindControl<Button>("ShowMobile")!;
            button.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(owner.OwnedWindows.Count).IsEqualTo(1);
            var editor = (MobileWindow)owner.OwnedWindows[0];
            button.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(owner.OwnedWindows.Count).IsEqualTo(1);
            await Assert.That(ReferenceEquals(editor, owner.OwnedWindows[0])).IsTrue();
            editor.Close();
            button.RaiseEvent(new(Button.ClickEvent));
            await Assert.That(owner.OwnedWindows.Count).IsEqualTo(1);
            await Assert.That(ReferenceEquals(editor, owner.OwnedWindows[0])).IsFalse();
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Requires an explicit listener start and keeps optional access off by default.</summary>
    /// <returns>The window checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ExplicitConsent() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), static () => []);
        var window = new MobileWindow(host);
        window.Show();
        try
        {
            var model = (MobileAccessViewModel)window.DataContext!;
            await Assert.That(model.Enabled).IsFalse();
            await Assert.That(model.Port).IsEqualTo("47831");
            await Assert.That(model.MayReview).IsFalse();
            await Assert.That(model.MayAnswer).IsFalse();
            await Assert.That(model.MayQueue).IsFalse();
            await Assert.That(model.Alerts).IsFalse();
            await Assert.That(window.FindControl<TextBlock>("AppleSetup")!.Text).IsEqualTo(host.AppleSetup);
            await Assert.That(window.FindControl<TextBlock>("AndroidSetup")!.Text).IsEqualTo(host.AndroidSetup);
            await Assert.That(window.FindControl<TextBlock>("DeliveryStatus")!.Text).IsEqualTo(host.AlertStatus);
            await Assert.That(window.FindControl<Button>("MobileOffer")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("MobileRevoke")!.IsEnabled).IsFalse();
            model.Offer();
            await Assert.That(model.HasTicket).IsFalse();
            await Assert.That(model.Status).Contains("Enable the listener");
            await Pictures.SaveAsync(window, "mobile-access-disabled");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks ticket cancellation, stopping and safe window cleanup.</summary>
    /// <param name="width">The editor width.</param>
    /// <param name="height">The editor height.</param>
    /// <returns>The window checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [Arguments(640, 550)]
    [Arguments(820, 800)]
    internal Task TicketLifecycle(int width, int height) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), static () => []);
        host.Start("127.0.0.1", 0);
        var window = new MobileWindow(host) { Width = width, Height = height };
        window.Show();
        try
        {
            var model = (MobileAccessViewModel)window.DataContext!;
            await Assert.That(model.Enabled).IsTrue();
            await Assert.That(model.CanOffer || window.FindControl<Button>("MobileOffer")!.IsEnabled).IsFalse();
            model.Offer();
            await Assert.That(model.HasTicket).IsFalse();
            await Assert.That(model.Status).Contains("cannot connect a real phone");
            model.AllowLocalTesting = true;
            await Assert.That(window.FindControl<ComboBox>("MobileAddress")!.IsEnabled).IsFalse();
            model.Offer();
            await Assert.That(model.HasTicket).IsTrue();
            var ticket = window.FindControl<TextBox>("MobileTicket")!;
            await Assert.That(ticket.IsVisible).IsFalse();
            model.RevealTicket = true;
            window.UpdateLayout();
            await Assert.That(ticket.IsEffectivelyVisible).IsTrue();
            var settings = window.FindControl<ScrollViewer>("MobileSettings")!;
            var panel = window.FindControl<StackPanel>("MobileTicketPanel")!;
            var status = window.FindControl<TextBlock>("MobileStatus")!;
            var top = panel.TranslatePoint(default, window)!.Value.Y;
            await Assert.That(settings.TranslatePoint(default, window)!.Value.Y + settings.Bounds.Height).IsLessThanOrEqualTo(top);
            var bottom = top + panel.Bounds.Height;
            var statusTop = status.TranslatePoint(default, window)!.Value.Y;
            await Assert.That(bottom).IsLessThanOrEqualTo(statusTop);
            await Assert.That(statusTop + status.Bounds.Height).IsLessThanOrEqualTo(window.ClientSize.Height);
            model.Cancel();
            await Assert.That(model.RevealTicket).IsFalse();
            await Assert.That(model.Ticket).IsEmpty();
            await Assert.That(model.HasTicket).IsFalse();
            model.Offer();
            await Assert.That(model.HasTicket).IsTrue();
            model.AllowLocalTesting = false;
            await Assert.That(model.HasTicket).IsFalse();
            await Assert.That(model.CanOffer).IsFalse();
            model.AllowLocalTesting = true;
            model.Offer();
            window.Close();
            await Assert.That(model.Ticket).IsEmpty();
            await Assert.That(host.Enabled).IsTrue();
            await model.StopAsync();
            await Assert.That(host.Enabled).IsFalse();
            await Assert.That(model.AllowLocalTesting).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Rejects invalid port input before opening a listener.</summary>
    /// <returns>The input checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InvalidPort() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, static (_, _, _) => Task.FromResult(new MobileReply()), static () => []);
        var model = new MobileAccessViewModel(host) { Port = "65536" };
        model.Start();
        await Assert.That(host.Enabled).IsFalse();
        await Assert.That(model.Status).Contains("between 1 and 65535");
    });
}
