// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Connects reviewed local previews to the task draft.</summary>
internal sealed partial class ProjectView
{
    /// <summary>Opens workspace service discovery for the selected project.</summary>
    /// <param name="sender">Service action.</param>
    /// <param name="args">Click event.</param>
    internal void OnServices(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } owner)
        {
            return;
        }

        new ServicesWindow(new(main.Services)).Show(owner);
    }

    /// <summary>Opens a local preview that adds only reviewed metadata to the composer.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnPreview(object? sender, RoutedEventArgs args) => _ = PreviewAsync();

    /// <summary>Owns the preview dialog until it closes.</summary>
    /// <returns>The dialog lifetime.</returns>
    private async Task PreviewAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window { DataContext: MainViewModel main } window)
        {
            return;
        }

        using var preview = new PreviewWindow(text => main.Composer.Prompt += $"\n\n{text}");
        await preview.ShowDialog(window);
    }
}
