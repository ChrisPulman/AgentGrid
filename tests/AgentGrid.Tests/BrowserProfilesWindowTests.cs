// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Browsing;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Checks review, selection, and destructive consent in the browser profile dialog.</summary>
[NotInParallel]
internal sealed class BrowserProfilesWindowTests
{
    /// <summary>The import review control name.</summary>
    private const string ReviewButton = "ReviewImportButton";

    /// <summary>The deletion control name.</summary>
    private const string DeleteButton = "DeleteProfileButton";

    /// <summary>The profile tab control.</summary>
    private const string SectionsName = "ProfileSections";

    /// <summary>The import action.</summary>
    private const string ApplyButton = "ApplyImportButton";

    /// <summary>The reviewed settings.</summary>
    private const string PreviewName = "ImportPreview";

    /// <summary>The confirmation tab index.</summary>
    private const int DeleteTab = 2;

    /// <summary>The exact imported bookmark.</summary>
    private static readonly string[] ExpectedBookmarks = ["https://example.com/path"];

    /// <summary>Editing pasted settings or selecting another profile invalidates a previous review.</summary>
    /// <returns>The headless UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ImportConsentTracksExactReview() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        var first = profiles.Create("Work");
        var second = profiles.Create("Personal");
        var window = new BrowserProfilesWindow(profiles, first);
        window.Show();
        try
        {
            window.FindControl<TabControl>(SectionsName)!.SelectedIndex = 1;
            var json = window.FindControl<TextBox>("ImportJson")!;
            var consent = window.FindControl<CheckBox>("ImportConsent")!;
            var apply = window.FindControl<Button>(ApplyButton)!;
            await Assert.That(consent.IsEnabled).IsFalse();
            json.Text = "{\"bookmarks\":[\"https://example.com/path\"],\"width\":1024,\"height\":768}";
            Click(window, ReviewButton);
            await Assert.That(consent.IsEnabled).IsTrue();
            await Assert.That(window.FindControl<TextBox>(PreviewName)!.Text).Contains("https://example.com/path");
            await Assert.That(apply.IsEnabled).IsFalse();
            consent.IsChecked = true;
            await Assert.That(apply.IsEnabled).IsTrue();
            json.Text += " ";
            await Assert.That(consent.IsChecked).IsFalse();
            await Assert.That(apply.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<TextBox>(PreviewName)!.Text).IsEqualTo(string.Empty);
            Click(window, ReviewButton);
            consent.IsChecked = true;
            var list = window.FindControl<ListBox>("ProfileList")!;
            list.SelectedIndex = Array.FindIndex((BrowserProfile[])list.ItemsSource!, item => item.Id == second.Id);
            await Assert.That(((BrowserProfile)list.SelectedItem!).Id).IsEqualTo(second.Id);
            await Assert.That(consent.IsChecked).IsFalse();
            await Assert.That(apply.IsEnabled).IsFalse();
            await Assert.That(Array.Find(profiles.List(), profile => profile.Id == first.Id)!.Bookmarks).IsEmpty();
            Click(window, ReviewButton);
            consent.IsChecked = true;
            Click(window, ApplyButton);
            await Assert.That(Array.Find(profiles.List(), profile => profile.Id == second.Id)!.Bookmarks).IsEquivalentTo(ExpectedBookmarks);
            await Assert.That(consent.IsChecked).IsFalse();
            await Assert.That(apply.IsEnabled).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Omitted settings are shown before replacement and stale approvals cannot overwrite edits.</summary>
    /// <returns>The headless review checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PartialImportShowsReplacement() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        const int originalWidth = 1024;
        const int originalHeight = 768;
        const int changedHeight = 900;
        var profile = profiles.Create("Work") with { Bookmarks = ExpectedBookmarks, Width = originalWidth, Height = originalHeight };
        profiles.Save(profile);
        var window = new BrowserProfilesWindow(profiles, profile);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            var sections = window.FindControl<TabControl>(SectionsName)!;
            sections.SelectedIndex = 1;
            window.FindControl<TextBox>("ImportJson")!.Text = "{\"width\":900}";
            Click(window, ReviewButton);
            var impact = window.FindControl<TextBlock>("ImportImpact")!;
            await Assert.That(impact.Text).Contains("Work").And.Contains("1024 × 768 → 900 × 800").And.Contains("All existing bookmarks");
            await Assert.That(window.FindControl<TextBox>(PreviewName)!.Text).Contains(ExpectedBookmarks[0]);
            await Pictures.SaveAsync(window, "profiles-replacement");
            var consent = window.FindControl<CheckBox>("ImportConsent")!;
            consent.IsChecked = true;
            sections.SelectedIndex = 0;
            await Assert.That(consent.IsChecked).IsFalse();
            await Assert.That(impact.Text).IsEqualTo(string.Empty);
            sections.SelectedIndex = 1;
            Click(window, ReviewButton);
            consent.IsChecked = true;
            profiles.Save(profile with { Height = changedHeight });
            Click(window, ApplyButton);
            await Assert.That(profiles.List()[0].Height).IsEqualTo(changedHeight);
            await Assert.That(consent.IsChecked).IsFalse();
            await Assert.That(window.FindControl<TextBlock>("Status")!.Text).Contains("changed");
            Click(window, ReviewButton);
            consent.IsChecked = true;
            Click(window, ApplyButton);
            sections.SelectedIndex = 0;
            await Assert.That(window.FindControl<StackPanel>("EmptyBookmarks")!.IsVisible).IsTrue();
            await Assert.That(profiles.List()[0].Bookmarks).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Deletion requires fresh consent for each selected profile.</summary>
    /// <returns>The headless deletion checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DeletionRequiresExplicitConsent() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var profiles = new BrowserProfiles(folder.Path);
        var first = profiles.Create("Work");
        var second = profiles.Create("Personal");
        var window = new BrowserProfilesWindow(profiles, first);
        window.Show();
        try
        {
            var count = profiles.List().Length;
            var sections = window.FindControl<TabControl>(SectionsName)!;
            sections.SelectedIndex = DeleteTab;
            await Assert.That(window.FindControl<TextBlock>("DeleteLabel")!.Text).Contains(first.Name);
            var delete = window.FindControl<Button>(DeleteButton)!;
            await Assert.That(delete.IsEffectivelyEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("RemoveBookmarkButton")!.IsEffectivelyEnabled).IsFalse();
            Click(window, DeleteButton);
            await Assert.That(profiles.List().Length).IsEqualTo(count);
            var consent = window.FindControl<CheckBox>("DeleteConsent")!;
            consent.IsChecked = true;
            await Assert.That(delete.IsEffectivelyEnabled).IsTrue();
            sections.SelectedIndex = 0;
            sections.SelectedIndex = DeleteTab;
            await Assert.That(consent.IsChecked).IsFalse();
            consent.IsChecked = true;
            var list = window.FindControl<ListBox>("ProfileList")!;
            list.SelectedIndex = Array.FindIndex((BrowserProfile[])list.ItemsSource!, item => item.Id == second.Id);
            await Assert.That(((BrowserProfile)list.SelectedItem!).Id).IsEqualTo(second.Id);
            await Assert.That(consent.IsChecked).IsFalse();
            Click(window, DeleteButton);
            await Assert.That(profiles.List().Length).IsEqualTo(count);
            consent.IsChecked = true;
            Click(window, DeleteButton);
            await Assert.That(Array.Exists(profiles.List(), profile => profile.Id == second.Id)).IsFalse();
            await Assert.That(sections.SelectedIndex).IsEqualTo(0);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Invokes the named button through its routed click event.</summary>
    /// <param name="window">The dialog.</param>
    /// <param name="name">The control name.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Click(Window window, string name) => window.FindControl<Button>(name)!.RaiseEvent(new(Button.ClickEvent));
}
