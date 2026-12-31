// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Browsing;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Reviews isolated browser profiles and explicitly approved settings imports.</summary>
internal sealed partial class BrowserProfilesWindow : Window
{
    /// <summary>The local profile store.</summary>
    private readonly BrowserProfiles _profiles;

    /// <summary>The exact reviewed import awaiting consent.</summary>
    private BrowserImport? _preview;

    /// <summary>Initializes a new instance of the <see cref="BrowserProfilesWindow"/> class.</summary>
    /// <param name="profiles">The profile store, accessed only while the engine is stopped.</param>
    /// <param name="selected">The previously selected profile.</param>
    internal BrowserProfilesWindow(BrowserProfiles profiles, BrowserProfile? selected)
    {
        _profiles = profiles;
        InitializeComponent();
        ProfileSections.SelectionChanged += SectionChanged;
        Refresh(selected?.Id);
    }

    /// <summary>Gets the selected profile.</summary>
    private BrowserProfile? Selected => ProfileList.SelectedItem as BrowserProfile;

    /// <summary>Handles a changed profile.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ProfileChanged(object? sender, SelectionChangedEventArgs e) => UpdateSelection();

    /// <summary>Creates a named isolated profile.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CreateProfile(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        var profile = _profiles.Create(ProfileName.Text ?? string.Empty);
        ProfileName.Text = string.Empty;
        Refresh(profile.Id);
    });

    /// <summary>Deletes only after explicit cookie deletion consent.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void DeleteProfile(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        if (Selected is not { } profile || DeleteConsent.IsChecked != true)
        {
            Status.Text = "Confirm deletion of this profile's cookies and sign-ins first.";
            return;
        }

        _profiles.Delete(profile);
        ProfileSections.SelectedIndex = 0;
        Refresh(null);
        Status.Text = $"Deleted {profile.Name}.";
    });

    /// <summary>Adds one validated bookmark.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddBookmark(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        if (Selected is not { } profile)
        {
            return;
        }

        _profiles.Save(profile with { Bookmarks = [.. profile.Bookmarks, BookmarkAddress.Text ?? string.Empty] });
        BookmarkAddress.Text = string.Empty;
        Refresh(profile.Id);
    });

    /// <summary>Removes only the selected bookmark.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RemoveBookmark(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        var index = BookmarkList.SelectedIndex;
        if (Selected is not { } profile || index < 0)
        {
            return;
        }

        var bookmarks = new List<string>(profile.Bookmarks);
        bookmarks.RemoveAt(index);
        _profiles.Save(profile with { Bookmarks = [.. bookmarks] });
        Refresh(profile.Id);
    });

    /// <summary>Invalidates consent whenever the pasted JSON changes.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ImportEdited(object? sender, TextChangingEventArgs e) => ResetReview();

    /// <summary>Shows exact validated settings as inert text before enabling consent.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReviewImport(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        ResetReview();
        if (Selected is not { } profile)
        {
            return;
        }

        _preview = BrowserProfiles.Review(ImportJson.Text ?? string.Empty);
        ImportImpact.Text = $"{profile.Name} · {profile.Width} × {profile.Height} → {_preview.Width} × {_preview.Height}"
            + $" · Bookmarks {profile.Bookmarks.Length} → {_preview.Bookmarks.Length}";
        if (profile.Bookmarks.Length > 0 && _preview.Bookmarks.Length == 0)
        {
            ImportImpact.Text += " · All existing bookmarks will be removed.";
        }

        ImportPreview.Text = $"New bookmarks ({_preview.Bookmarks.Length}):\n{string.Join('\n', _preview.Bookmarks)}"
            + $"\nCurrent bookmarks ({profile.Bookmarks.Length}):\n{string.Join('\n', profile.Bookmarks)}";
        ImportConsent.IsEnabled = true;
    });

    /// <summary>Enables import only for an explicitly consented review.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ConsentChanged(object? sender, RoutedEventArgs e) => ApplyImportButton.IsEnabled = _preview is not null && ImportConsent.IsChecked == true;

    /// <summary>Applies the exact reviewed object to the selected profile.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ApplyImport(object? sender, RoutedEventArgs e) => Perform(() =>
    {
        if (Selected is not { } profile || _preview is null || ImportConsent.IsChecked != true)
        {
            return;
        }

        var current = Array.Find(_profiles.List(), item => item.Id == profile.Id);
        if (current is null || current.Name != profile.Name || current.Width != profile.Width
            || current.Height != profile.Height || !current.Bookmarks.AsSpan().SequenceEqual(profile.Bookmarks))
        {
            Refresh(profile.Id);
            Status.Text = "The saved profile changed. Check the selection and review the import again.";
            return;
        }

        var imported = _profiles.Import(profile, _preview, true);
        Refresh(imported.Id);
        Status.Text = "Reviewed settings imported.";
    });

    /// <summary>Returns the selected profile to the stopped browser owner.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void UseProfile(object? sender, RoutedEventArgs e) => Close(Selected);

    /// <summary>Dismisses profile selection.</summary>
    /// <param name="sender">The action control.</param>
    /// <param name="e">The control event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel(object? sender, RoutedEventArgs e) => Close(null);

    /// <summary>Refreshes the profile list and selection.</summary>
    /// <param name="id">The desired selection.</param>
    private void Refresh(Guid? id)
    {
        var profiles = _profiles.List();
        ProfileList.ItemsSource = profiles;
        ProfileList.SelectedItem = Array.Find(profiles, profile => profile.Id == id) ?? (profiles.Length > 0 ? profiles[0] : null);
        UpdateSelection();
    }

    /// <summary>Discards an unfinished confirmation when leaving its tab.</summary>
    /// <param name="sender">The profile sections.</param>
    /// <param name="e">The selection event, which may bubble from a list.</param>
    private void SectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.Source != ProfileSections)
        {
            return;
        }

        ResetReview();
        DeleteConsent.IsChecked = false;
        Status.Text = string.Empty;
    }

    /// <summary>Updates controls and discards all stale consent.</summary>
    private void UpdateSelection()
    {
        ResetReview();
        Status.Text = string.Empty;
        DeleteConsent.IsChecked = false;
        var profile = Selected;
        DeleteLabel.Text = profile is null ? string.Empty : $"Permanently delete {profile.Name}";
        ProfileHeading.Text = profile?.Name ?? "Select a profile";
        Dimensions.Text = profile is null ? string.Empty : $"Window: {profile.Width} × {profile.Height}";
        BookmarkList.ItemsSource = profile?.Bookmarks ?? [];
        EmptyBookmarks.IsVisible = profile is { Bookmarks.Length: 0 };
        BookmarkList.IsVisible = !EmptyBookmarks.IsVisible;
        UseProfileButton.IsEnabled = profile is not null;
        EmptyProfiles.IsVisible = profile is null;
        ProfileDetails.IsVisible = profile is not null;
        AddBookmarkButton.IsEnabled = profile is not null;
        ReviewImportButton.IsEnabled = profile is not null;
    }

    /// <summary>Discards the import preview and its consent.</summary>
    private void ResetReview()
    {
        _preview = null;
        ImportImpact.Text = string.Empty;
        ImportPreview.Text = string.Empty;
        ImportConsent.IsChecked = false;
        ImportConsent.IsEnabled = false;
        ApplyImportButton.IsEnabled = false;
    }

    /// <summary>Reports expected storage and validation failures without closing the dialog.</summary>
    /// <param name="action">The user operation.</param>
    private void Perform(Action action)
    {
        try
        {
            Status.Text = string.Empty;
            action();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            Status.Text = exception.Message;
        }
    }
}
