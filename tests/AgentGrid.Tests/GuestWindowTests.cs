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

namespace AgentGrid.Tests;

/// <summary>Checks the explicit guest consent and moderation surface in both themes.</summary>
[NotInParallel]
internal sealed class GuestWindowTests
{
    /// <summary>Initial sharing requires a captured preview and explicit consent.</summary>
    /// <param name="theme">The application theme.</param>
    /// <returns>The consent controls and rendered preview checks.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RequiresReviewedHistory(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var model = new GuestReviewViewModel(static () => null, static _ => false, static (_, _, _) => Task.FromResult(false));
        var window = new GuestWindow(model);
        window.Show();
        try
        {
            window.UpdateLayout();
            await Assert.That(window.FindControl<CheckBox>("GuestConsent")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("GuestShare")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("GuestCapture")!.IsEnabled).IsTrue();
            await Assert.That(model.HasPreview).IsFalse();
            await Assert.That(window.FindControl<TextBox>("GuestLink")!.IsReadOnly).IsTrue();
            await Pictures.SaveAsync(window, $"guest-review-{theme.ToString().ToLowerInvariant()}");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Opening moderation never enables acceptance or rejection without a selected reply.</summary>
    /// <returns>The empty moderation state and rendered queue checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RequiresReplySelection() => HeadlessApp.RunAsync(static async () =>
    {
        var model = new GuestReviewViewModel(static () => null, static _ => false, static (_, _, _) => Task.FromResult(false));
        var window = new GuestWindow(model);
        window.Show();
        try
        {
            window.FindControl<TabControl>("GuestSections")!.SelectedIndex = 1;
            window.UpdateLayout();
            await Assert.That(window.FindControl<Button>("GuestAccept")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("GuestReject")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<ListBox>("GuestQueue")!.SelectedItem).IsNull();
            var reply = new GuestReply(Guid.NewGuid(), "Please review the proposed acceptance criteria.", "review.txt", "Confirm the expected behavior before proceeding."u8.ToArray());
            model.Pending.Add(reply);
            model.Selected = reply;
            window.UpdateLayout();
            await Assert.That(window.FindControl<SelectableTextBlock>("GuestMessage")!.Text).IsEqualTo(reply.Message);
            await Assert.That(window.FindControl<SelectableTextBlock>("GuestAttachment")!.Text).IsEqualTo(reply.AttachmentPreview);
            await Assert.That(window.FindControl<Button>("GuestAccept")!.IsEnabled).IsFalse();
            await Pictures.SaveAsync(window, "guest-review-queue");
            model.Selected = null;
            window.UpdateLayout();
            await Assert.That(window.FindControl<SelectableTextBlock>("GuestMessage")!.Text).IsEqualTo(string.Empty);
            await Assert.That(window.FindControl<SelectableTextBlock>("GuestAttachment")!.Text).IsEqualTo(string.Empty);
        }
        finally
        {
            window.Close();
        }
    });
}
