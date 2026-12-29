// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews application plugin revisions and their permissions before activation.</summary>
internal sealed partial class PluginsWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="PluginsWindow"/> class.</summary>
    internal PluginsWindow()
        : this(new PluginsViewModel())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PluginsWindow"/> class.</summary>
    /// <param name="model">Plugin session owned by the window.</param>
    internal PluginsWindow(PluginsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        BrowseFileButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = model.IsCatalog ? "Choose private plugin catalog" : "Choose plugin manifest",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JSON files") { Patterns = ["*.json"] }],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
            {
                model.Location = path;
            }
        };
        BrowseFolderButton.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose plugin folder", AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            {
                model.Location = path;
            }
        };
        LoadCatalogButton.Click += async (_, _) => await model.LoadCatalogAsync();
        ReviewButton.Click += async (_, _) =>
        {
            await model.ReviewAsync();
            ReviewScroll.ScrollToHome();
        };

        BackButton.Click += (_, _) => model.CancelReview();
        ActivateButton.Click += (_, _) => model.Activate();
        RevokeButton.Click += (_, _) => model.Revoke();
        RollbackButton.Click += (_, _) =>
        {
            model.ReviewRollback();
            ReviewScroll.ScrollToHome();
        };

        CloseButton.Click += (_, _) => Close();
        Closed += (_, _) => model.Dispose();
    }
}
