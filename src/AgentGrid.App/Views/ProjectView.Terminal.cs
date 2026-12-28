// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Opens explicit terminal sessions pinned to a project's selected host folder.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Opens terminal controls without starting a shell or executing input.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnTerminal(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ProjectViewModel project || TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        if (project.CreateTerminal(text => main.Composer.Prompt += $"\n\n{text}") is { } model)
        {
            await new TerminalWindow(model).ShowDialog(owner);
        }
    }
}
