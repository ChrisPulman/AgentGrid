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
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the composer's compact secondary controls.</summary>
[NotInParallel]
internal sealed class ComposerOptionsTests
{
    /// <summary>The keyboard disclosure preserves the draft and keeps primary actions accessible.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OptionsShortcutPreservesDraft() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var view = window.FindControl<ComposerView>("Composer")!;
        var options = view.FindControl<ToggleButton>("ComposerOptions")!;
        var drafts = view.FindControl<Button>("DraftsButton")!;
        var prompt = view.FindControl<TextBox>("PromptBox")!;
        window.UpdateLayout();
        await Assert.That(options.IsChecked == true).IsFalse();
        await Assert.That(drafts.IsEffectivelyVisible).IsFalse();
        await Assert.That(view.FindControl<Button>("AttachButton")!.IsEffectivelyVisible).IsTrue();
        await Assert.That(view.FindControl<Button>("ReferenceButton")!.IsEffectivelyVisible).IsTrue();
        _ = prompt.Focus();
        window.KeyTextInput("Review this task");
        Shortcut(window);
        window.UpdateLayout();
        await Assert.That(options.IsChecked == true).IsTrue();
        await Assert.That(drafts.IsEffectivelyVisible).IsTrue();
        await Assert.That(drafts.IsFocused).IsTrue();
        Shortcut(window);
        await Assert.That(options.IsChecked == true).IsFalse();
        await Assert.That(prompt.IsFocused).IsTrue();
        await Assert.That(main.Composer.Prompt).IsEqualTo("Review this task");
        await Assert.That(main.Selected).IsNull();
        window.Close();
    });

    /// <summary>Presses the secondary controls shortcut.</summary>
    /// <param name="window">The test window.</param>
    private static void Shortcut(Window window)
    {
        const RawInputModifiers Modifiers = RawInputModifiers.Control | RawInputModifiers.Shift;
        window.KeyPress(Key.O, Modifiers, PhysicalKey.None, null);
        window.KeyRelease(Key.O, Modifiers, PhysicalKey.None, null);
    }
}
