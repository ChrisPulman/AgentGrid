// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews fleet usage, estimated costs and shared quota snapshots.</summary>
internal sealed partial class FleetWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="FleetWindow"/> class.</summary>
    /// <param name="model">The fleet usage and configuration model.</param>
    internal FleetWindow(FleetViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        RefreshButton.Click += (_, _) => model.Refresh();
        SaveButton.Click += (_, _) => model.SaveConfiguration();
        CloseButton.Click += (_, _) => Close();
        ImportButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import shared quota snapshots",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Quota JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"] }],
            });
            if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            {
                model.ImportQuotas(path);
            }
        };
        ExportButton.Click += async (_, _) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export fleet usage",
                SuggestedFileName = "fleet-usage.csv",
                DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("Usage CSV") { Patterns = ["*.csv"], MimeTypes = ["text/csv"] }],
            });
            if (file?.TryGetLocalPath() is { } path)
            {
                model.Export(path);
            }
        };
    }
}
