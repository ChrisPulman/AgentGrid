// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Applies reviewed suggestions only to the invoking editor.</summary>
internal sealed partial class ThreadView
{
    /// <summary>Reviews a replacement title for this conversation.</summary>
    /// <param name="sender">The invoking button.</param>
    /// <param name="args">Click event.</param>
    internal async void OnSuggestTitle(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ThreadViewModel thread || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        var taskId = thread.TaskId;
        var hostId = thread.HostId;
        var leader = thread.TitleRoute;
        var model = main.CreateTitleSuggestion(thread);
        var result = await new TitleSuggestionWindow(model).ShowDialog<string?>(owner);
        if (result is not null && thread.TaskId == taskId && thread.HostId == hostId && thread.TitleRoute == leader)
        {
            main.UseTitle(thread, result);
        }
    }
}
