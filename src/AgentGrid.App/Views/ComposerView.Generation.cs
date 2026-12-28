// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Applies reviewed suggestions only to the invoking editor.</summary>
internal sealed partial class ComposerView
{
    /// <summary>Chooses an installation for a manual send.</summary>
    /// <param name="sender">The invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnAccounts(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await new AccountWindow(main).ShowDialog(owner);
        _ = PromptBox.Focus();
    }

    /// <summary>Reviews voice input before changing the unsent draft.</summary>
    /// <param name="sender">Invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnVoice(object? sender, RoutedEventArgs args)
    {
        if (!IsDictating && DataContext is MainViewModel main)
        {
            await VoiceEditor.OpenAsync(PromptBox, "Review task audio", main);
        }
    }

    /// <summary>Stages a cleaned copy without rewriting the original conversation.</summary>
    /// <param name="sender">The invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnCleanup(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var original = main.Composer.Prompt;
        var model = main.CreateGeneration(GenerationPurpose.Cleanup, original);
        var result = await new GenerationWindow(model).ShowDialog<string?>(owner);
        if (result is not null && main.Composer.Prompt == original)
        {
            main.Composer.Prompt = result;
        }

        _ = PromptBox.Focus();
    }
}
