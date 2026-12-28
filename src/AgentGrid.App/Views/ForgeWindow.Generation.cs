// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Applies reviewed suggestions only to the invoking editor.</summary>
internal sealed partial class ForgeWindow
{
    /// <summary>Edits the existing pinned publication preview without publishing it.</summary>
    /// <param name="sender">The invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnDraftRequest(object? sender, RoutedEventArgs args)
    {
        if (Owner?.DataContext is not MainViewModel main || _model.Publication is not { } draft)
        {
            return;
        }

        var model = main.CreateGeneration(GenerationPurpose.PullRequest, $"{_model.Title}\n\n{_model.Body}");
        var result = await new GenerationWindow(model).ShowDialog<string?>(this);
        if (result is null || _model.Publication != draft)
        {
            return;
        }

        const int titleAndBody = 2;
        var lines = result.Split('\n', titleAndBody);
        _model.Title = lines[0].Trim();
        _model.Body = lines[1].Trim();
    }
}
