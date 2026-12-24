// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Shows the settings that only the owner of this computer can change.</summary>
internal sealed partial class LocalNodeView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="LocalNodeView"/> class.</summary>
    public LocalNodeView() => InitializeComponent();

    /// <summary>Lets the user choose a folder of this computer.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnChooseFolder(object? sender, RoutedEventArgs e) => _ = ChooseFolderAsync();

    /// <summary>Shows the folder dialog of the operating system.</summary>
    /// <returns>A task that ends when the user has chosen.</returns>
    private async Task ChooseFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true } storage || (DataContext as SettingsViewModel)?.Local is not { } local)
        {
            return;
        }

        var start = Directory.Exists(local.Folder) ? await storage.TryGetFolderFromPathAsync(local.Folder) : null;
        var folders = await storage.OpenFolderPickerAsync(new() { Title = "Folder without a project", SuggestedStartLocation = start });
        if (folders is [var folder] && folder.TryGetLocalPath() is { } path)
        {
            local.Folder = path;
        }
    }
}
