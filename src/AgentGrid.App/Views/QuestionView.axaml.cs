// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Shows one of the open questions of a task.</summary>
internal sealed partial class QuestionView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="QuestionView"/> class.</summary>
    public QuestionView() => InitializeComponent();

    /// <summary>Previews an explicitly selected text file in the current answer.</summary>
    /// <param name="sender">The attach button.</param>
    /// <param name="args">The click.</param>
    internal async void OnAttachReplyFile(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: QuestionViewModel question } || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new() { Title = "Include a text file in your answer", AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            question.AttachTextFile(path);
        }
    }
}
