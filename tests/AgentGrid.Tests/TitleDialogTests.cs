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
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;

namespace AgentGrid.Tests;

/// <summary>Checks the editable title returned to the task owner.</summary>
[NotInParallel]
internal sealed class TitleDialogTests
{
    /// <summary>Only explicit acceptance returns the edited title.</summary>
    /// <param name="theme">The window theme.</param>
    /// <param name="key">The user's decision.</param>
    /// <returns>The modal interaction.</returns>
    [Test]
    [Arguments(ThemeChoice.Light, Key.Enter)]
    [Arguments(ThemeChoice.Light, Key.Escape)]
    [Arguments(ThemeChoice.Dark, Key.Enter)]
    [Arguments(ThemeChoice.Dark, Key.Escape)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewTitle(ThemeChoice theme, Key key) => HeadlessApp.RunAsync(async () =>
    {
        const string Edited = "Review the latest test results";
        using var themes = new ThemeService(Application.Current!, theme);
        var owner = new Window();
        owner.Show();
        var model = new TitleSuggestionViewModel("Review tests", static (_, _) => Task.FromResult("Suggested title"));
        var dialog = new TitleSuggestionWindow(model);
        dialog.Width = dialog.MinWidth;
        try
        {
            var result = dialog.ShowDialog<string?>(owner);
            var editor = dialog.FindControl<TextBox>("TitleEditor")!;
            await Wait.UntilAsync(() => editor.IsFocused && !model.Busy);
            await Assert.That(dialog.ActualThemeVariant).IsEqualTo(theme == ThemeChoice.Dark ? ThemeVariant.Dark : ThemeVariant.Light);
            await Pictures.SaveAsync(dialog, $"title-selected-{theme}-{key}");
            await Assert.That(editor.SelectedText).IsEqualTo("Suggested title");
            dialog.KeyTextInput(Edited);
            await Assert.That(model.Output).IsEqualTo(Edited);
            await Pictures.SaveAsync(dialog, $"title-review-{theme}-{key}");
            dialog.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            owner.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            await Wait.UntilAsync(() => result.IsCompleted);
            await Assert.That(await result).IsEqualTo(key == Key.Enter ? Edited : null);
        }
        finally
        {
            if (dialog.IsVisible)
            {
                dialog.Close();
            }

            owner.Close();
        }
    });
}
