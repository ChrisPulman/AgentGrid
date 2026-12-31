// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews provider history imports and explicit native resumption.</summary>
internal sealed partial class SessionLibraryView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="SessionLibraryView"/> class.</summary>
    public SessionLibraryView()
    {
        InitializeComponent();
        ChooseFile.Click += OnFile;
        ChooseFolder.Click += OnFolder;
    }

    /// <summary>Chooses a single transcript without reading it.</summary>
    /// <param name="sender">Browse button.</param>
    /// <param name="args">Click event.</param>
    private async void OnFile(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not { } owner || DataContext is not SessionLibraryViewModel model)
        {
            return;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Choose a session file",
            FileTypeFilter = [new FilePickerFileType("Session transcripts") { Patterns = ["*.jsonl"] }],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
        {
            model.Source = path;
        }
    }

    /// <summary>Chooses a history directory or worktree without scanning it.</summary>
    /// <param name="sender">Browse button.</param>
    /// <param name="args">Click event.</param>
    private async void OnFolder(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not { } owner || DataContext is not SessionLibraryViewModel model)
        {
            return;
        }

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose a history folder or Git worktree" });
        if (folders.Count == 1 && folders[0].TryGetLocalPath() is { } path)
        {
            model.Source = path;
        }
    }
}
