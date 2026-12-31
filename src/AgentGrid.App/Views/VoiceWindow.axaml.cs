// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Dictation;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Reviews a voice clip and returns only an explicitly selected draft action.</summary>
internal sealed partial class VoiceWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="VoiceWindow"/> class.</summary>
    /// <param name="model">The isolated voice session for the destination editor.</param>
    internal VoiceWindow(VoiceViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        ConfigureInput(model);
        RecordButton.Click += async (_, _) => await model.RecordAsync();
        StopButton.Click += (_, _) => model.Stop();
        ImportButton.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a voice WAV file",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("WAV audio") { Patterns = ["*.wav"], MimeTypes = ["audio/wav", "audio/x-wav"] }],
            });
            if (files.Count == 1 && files[0].TryGetLocalPath() is { } path)
            {
                await model.LoadAsync(path);
            }
        };
        PlayButton.Click += async (_, _) => await model.PlayAsync();
        CleanupButton.Click += (_, _) => model.Cleanup();
        DiscardButton.Click += (_, _) => model.Discard();
        TranscribeButton.Click += async (_, _) => await model.PrepareAsync();
        ReviewButton.Click += async (_, _) =>
        {
            await model.PrepareAsync();
            if (model.HasReview)
            {
                UpdateLayout();
                _ = UploadDisclosure.Focus();
                UploadReview.BringIntoView();
            }
        };
        SendButton.Click += async (_, _) => await model.SendAsync();
        CancelButton.Click += (_, _) => Close();
        AttachButton.Click += (_, _) =>
        {
            if (model.CanAttach)
            {
                Close("attach");
            }
        };
        InsertButton.Click += (_, _) =>
        {
            if (model.CanAccept)
            {
                Close("text");
            }
        };
        Closing += (_, _) => model.Cancel();
    }

    /// <summary>Enumerates devices only on user request.</summary>
    /// <param name="model">Audio status.</param>
    private void ConfigureInput(VoiceViewModel model)
    {
        const string system = "System default";
        var refreshing = false;
        InputBox.ItemsSource = new[] { Microphone.Selection.Length == 0 ? system : Microphone.Selection };
        InputBox.SelectedIndex = 0;
        InputBox.DropDownOpened += (_, _) =>
        {
            try
            {
                refreshing = true;
                var names = Microphone.Inputs();
                var selected = Microphone.Selection;
                InputBox.ItemsSource = (string[])[system, .. names];
                InputBox.SelectedIndex = selected.Length == 0 ? 0 : Microphone.Index(selected, names) + 1;
            }
            catch (InvalidOperationException error)
            {
                model.Status = error.Message;
            }
            finally
            {
                refreshing = false;
            }
        };
        InputBox.SelectionChanged += (_, _) =>
        {
            if (!refreshing && InputBox.SelectedIndex >= 0 && InputBox.SelectedItem is string name)
            {
                Microphone.Selection = InputBox.SelectedIndex == 0 ? string.Empty : name;
            }
        };
    }
}
