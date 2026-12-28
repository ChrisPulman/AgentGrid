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
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks one-use account selection and preset editing in the headless dialog.</summary>
[NotInParallel]
internal sealed class AccountWindowTests
{
    /// <summary>Test account choice.</summary>
    private const string PresetLabel = "Careful work";

    /// <summary>No account leaves editing disabled and explains how to make one available.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UnavailableAccountDisablesSelection() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new AccountWindow(main);
        window.Show();
        try
        {
            await Assert.That(window.FindControl<Button>("UseButton")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<Button>("SaveButton")!.IsEnabled).IsFalse();
            await Assert.That(window.FindControl<TextBlock>("Ownership")!.Text).Contains("No authorized");
            window.ClearSelection(null, new());
            await Assert.That(main.NextAccount).IsNull();
            await Assert.That(window.FindControl<TextBlock>("Status")!.Text).Contains("cleared");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>An unavailable saved host remains unresolved rather than selecting another account.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MissingSavedHostDoesNotFallBack() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var settings = store.Load() with
        {
            AccountPresets = [new("Unavailable work", Guid.NewGuid(), "missing", "obsolete", "high")],
        };
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.AccountChoices.Length == 1 && main.AccountChoices[0].IsReady);
        var window = new AccountWindow(main);
        window.Show();
        try
        {
            window.FindControl<ListBox>("Presets")!.SelectedIndex = 0;
            await Assert.That(window.FindControl<ComboBox>("Accounts")!.SelectedIndex).IsEqualTo(-1);
            await Assert.That(window.FindControl<Button>("UseButton")!.IsEnabled).IsFalse();
            window.UseAccount(null, new());
            await Assert.That(main.NextAccount).IsNull();
            await Assert.That(window.FindControl<TextBlock>("Status")!.Text).Contains("Select an authorized");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Saving does not arm a turn, while explicit use arms and clear retains saved options.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PresetEditingDoesNotMutateNodeDefaults() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.AccountChoices.Length == 1 && main.AccountChoices[0].IsReady);
        var original = main.AccountChoices[0].ToProfile();
        var window = new AccountWindow(main);
        window.Show();
        try
        {
            window.FindControl<TextBox>("PresetName")!.Text = PresetLabel;
            window.SavePreset(null, new());
            await Assert.That(main.AccountOptions.Length).IsEqualTo(1);
            await Assert.That(main.NextAccount).IsNull();
            await Assert.That(main.AccountOptions[0].Label).IsEqualTo(PresetLabel);
            await Assert.That(main.AccountChoices[0].ToProfile().Model).IsEqualTo(original.Model);
            await Assert.That(main.AccountChoices[0].ToProfile().Effort).IsEqualTo(original.Effort);
            window.UseAccount(null, new());
            await Assert.That(main.NextAccount?.Label).IsEqualTo(PresetLabel);
            var clear = new AccountWindow(main);
            clear.ClearSelection(null, new());
            await Assert.That(main.NextAccount).IsNull();
            await Assert.That(main.AccountOptions.Length).IsEqualTo(1);
            clear.RemovePreset(null, new());
            await Assert.That(main.AccountOptions.Length).IsEqualTo(1);
            clear.FindControl<ListBox>("Presets")!.SelectedIndex = 0;
            clear.RemovePreset(null, new());
            await Assert.That(main.AccountOptions).IsEmpty();
            clear.Close();
        }
        finally
        {
            window.Close();
        }
    });
}
