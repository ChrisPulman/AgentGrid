// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Applies reviewed suggestions only to the invoking editor.</summary>
internal sealed partial class WorktreeWindow
{
    /// <summary>Suggests a branch name without creating it.</summary>
    /// <param name="sender">The invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnSuggestBranch(object? sender, RoutedEventArgs args)
    {
        if (Owner?.DataContext is not MainViewModel main)
        {
            return;
        }

        var source = _model.Branch.Length > 0 ? _model.Branch : main.Composer.Prompt;
        var model = main.CreateGeneration(GenerationPurpose.Branch, source);
        var result = await new GenerationWindow(model).ShowDialog<string?>(this);
        if (result is not null)
        {
            _model.Branch = result;
        }
    }
}
