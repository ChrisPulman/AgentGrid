// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews diagnostic health, repairs, timings and explicitly approved evidence actions.</summary>
internal sealed partial class DiagnosticsWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="DiagnosticsWindow"/> class.</summary>
    /// <param name="model">The diagnostic state and approval workflow.</param>
    internal DiagnosticsWindow(DiagnosticsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        RefreshButton.Click += (_, _) => model.Refresh();
        ClearTimingsButton.Click += (_, _) => model.ClearTimings();
        RepairButton.Click += (_, _) => model.ReviewRepair();
        InvestigateButton.Click += (_, _) => model.ReviewInvestigation();
        IssueButton.Click += (_, _) => model.ReviewIssue();
        CancelButton.Click += (_, _) => model.Cancel();
        ConfirmButton.Click += async (_, _) =>
        {
            await model.ConfirmAsync();
            if (model.InvestigationReady)
            {
                Close();
            }
        };
        CloseButton.Click += (_, _) => Close();
        Closing += (_, args) =>
        {
            args.Cancel = model.Busy;
            if (!model.Busy)
            {
                model.Cancel();
            }
        };
        ExportButton.Click += async (_, _) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Choose local diagnostic bundle destination",
                SuggestedFileName = "agentgrid-diagnostics.zip",
                DefaultExtension = "zip",
                FileTypeChoices = [new FilePickerFileType("Diagnostic ZIP bundle") { Patterns = ["*.zip"], MimeTypes = ["application/zip"] }],
            });
            if (file?.TryGetLocalPath() is { } path && IsVisible && !model.Busy && !model.Pending)
            {
                model.ReviewExport(path);
            }
        };
    }
}
