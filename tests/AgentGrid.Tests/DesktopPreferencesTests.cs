// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises desktop preferences with real Master views and the persisted settings boundary.</summary>
[NotInParallel]
internal sealed class DesktopPreferencesTests
{
    /// <summary>Save and rename remain assignable outside their editors.</summary>
    /// <param name="gesture">The configured command.</param>
    /// <param name="key">The input key.</param>
    /// <param name="modifiers">The modifier state.</param>
    /// <returns>The rendered shortcut checks.</returns>
    [Test]
    [Arguments("F2", Key.F2, RawInputModifiers.None)]
    [Arguments("Ctrl+S", Key.S, RawInputModifiers.Control)]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task LocalGestureOutsideEditor(string gesture, Key key, RawInputModifiers modifiers) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            var draft = new DesktopPreferences();
            draft.Bindings[nameof(ShortcutCommand.TogglePanel)] = gesture;
            await Assert.That(main.SavePreferences(draft)).IsTrue();
            _ = window.Composer.PromptBox.Focus();
            var pinned = main.Panel.IsPinned;
            Press(window, key, modifiers);
            await Assert.That(main.Panel.IsPinned).IsEqualTo(!pinned);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks that malformed preference types cannot discard a paired identity.</summary>
    /// <param name="json">Corrupt preference section.</param>
    /// <returns>The settings assertions.</returns>
    [Test]
    [Arguments("""{"Bindings":{"QuickOpen":null}}""")]
    [Arguments("""{"Hosts":{"bad":"Dark"}}""")]
    [Arguments("""{"Announcements":99}""")]
    [Arguments("""{"ReducedMotion":"yes"}""")]
    [Arguments("""{"Projects":null}""")]
    internal async Task PreservesIdentityOnInvalidPreferences(string json)
    {
        using var folder = new TestFolder();
        using var input = JsonDocument.Parse(json);
        var store = new MasterStore(folder.Path);
        var original = store.Load();
        store.Save(original with { Desktop = input.RootElement });
        var result = store.Load();
        var options = DesktopPreferences.Read(result.Desktop, out var invalid);
        await Assert.That(invalid).IsTrue();
        await Assert.That(result.Seed).IsEqualTo(original.Seed);
        await Assert.That(ShortcutMap.Validate(options.Bindings)).IsEmpty();
    }

    /// <summary>Checks precedence and snapshots across a settings round trip.</summary>
    /// <returns>The theme assertions.</returns>
    [Test]
    internal async Task ResolvesHostBeforeProjectAndDefault()
    {
        var project = Guid.NewGuid();
        var host = Guid.NewGuid();
        DesktopPreferences input = new() { Projects = { [project] = ThemeChoice.Light }, Hosts = { [host] = ThemeChoice.Dark } };
        var section = JsonSerializer.SerializeToElement(input, MasterJsonContext.Default.DesktopPreferences);
        var options = DesktopPreferences.Read(section, out var invalid);
        await Assert.That(invalid).IsFalse();
        await Assert.That(options.Resolve(project, host, ThemeChoice.System)).IsEqualTo(ThemeChoice.Dark);
        await Assert.That(options.Resolve(project, Guid.Empty, ThemeChoice.System)).IsEqualTo(ThemeChoice.Light);
        await Assert.That(options.Resolve(Guid.Empty, Guid.Empty, ThemeChoice.System)).IsEqualTo(ThemeChoice.System);
    }

    /// <summary>Routes remapped gestures and restores keyboard focus after leaving Settings.</summary>
    /// <returns>The UI assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeyboardOnlyNavigation() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            var draft = new DesktopPreferences();
            draft.Bindings[nameof(ShortcutCommand.FocusComposer)] = "F8";
            draft.Bindings[nameof(ShortcutCommand.Preferences)] = "F9";
            await Assert.That(main.SavePreferences(draft)).IsTrue();
            Press(window, Key.F8);
            await Wait.UntilAsync(() => window.Composer.PromptBox.IsFocused);
            Press(window, Key.F9);
            await Wait.UntilAsync(() => window.Settings.DoneSettings.IsFocused);
            Press(window, Key.Escape);
            await Wait.UntilAsync(() => !main.Settings.IsOpen && window.Composer.PromptBox.IsFocused);
            main.RightPanel.IsPinned = false;
            Press(window, Key.F6);
            await Wait.UntilAsync(() => window.Tabs.IsKeyboardFocusWithin);
            await Assert.That(main.RightPanel.IsOpen).IsTrue();
            Press(window, Key.F6, RawInputModifiers.Shift);
            await Wait.UntilAsync(() => window.Composer.PromptBox.IsFocused);
            await Assert.That(main.RightPanel.IsOpen).IsFalse();
            draft.Bindings[nameof(ShortcutCommand.QuickOpen)] = "F8";
            await Assert.That(main.SavePreferences(draft)).IsFalse();
            var restored = DesktopPreferences.Read(store.Load().Desktop, out var invalid);
            await Assert.That(invalid).IsFalse();
            await Assert.That(restored.Bindings[nameof(ShortcutCommand.FocusComposer)]).IsEqualTo("F8");
            await Assert.That(restored.Bindings[nameof(ShortcutCommand.QuickOpen)]).IsNotEqualTo("F8");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Bound shortcut fields expose their actual value without an unbound placeholder announcement.</summary>
    /// <returns>The accessibility and reset checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ShortcutEditorAnnouncements() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var editor = new PreferencesWindow();
        editor.Prepare(main);
        editor.Show();
        try
        {
            foreach (var child in editor.Gestures.Children)
            {
                var input = (TextBox)((Grid)child).Children[1];
                await Assert.That(AutomationProperties.GetName(input)).IsNotNullOrEmpty();
                await Assert.That(input.Text).IsNotNullOrEmpty();
                await Assert.That(string.IsNullOrEmpty(input.PlaceholderText)).IsTrue();
            }

            var quick = (TextBox)((Grid)editor.Gestures.Children[0]).Children[1];
            quick.Text = "F6";
            editor.OnSave(null, new());
            await Assert.That(editor.IsVisible).IsTrue();
            await Assert.That(editor.Message.Text).Contains("Next region");
            editor.OnReset(null, new());
            await Assert.That(quick.Text).IsEqualTo(main.Preferences.Bindings[nameof(ShortcutCommand.QuickOpen)]);
            await Pictures.SaveAsync(editor, "keyboard-accessibility");
        }
        finally
        {
            editor.Close();
        }
    });

    /// <summary>Presses and releases a key through the window's actual input pipeline.</summary>
    /// <param name="window">Master window.</param>
    /// <param name="key">Keyboard key.</param>
    /// <param name="modifiers">Held modifiers.</param>
    private static void Press(MainWindow window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
    }
}
