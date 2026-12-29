// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows an immediate title suggestion with explicit acceptance.</summary>
internal sealed partial class TitleSuggestionWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="TitleSuggestionWindow"/> class.</summary>
    /// <param name="model">The single-use title request.</param>
    internal TitleSuggestionWindow(TitleSuggestionViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        Opened += async (_, _) =>
        {
            await model.GenerateAsync();

            // An immediate reply can arrive before the window has applied its initial focus.
            // Select after layout so the first keystroke replaces the suggestion.
            Dispatcher.UIThread.Post(
                static state =>
                {
                    if (state is TitleSuggestionWindow { IsVisible: true } dialog)
                    {
                        _ = dialog.TitleEditor.Focus();
                        dialog.TitleEditor.SelectAll();
                    }
                },
                this,
                DispatcherPriority.Background);
        };
        LeaveButton.Click += (_, _) => Close();
        UseButton.Click += (_, _) =>
        {
            if (model.Accept() is { } title)
            {
                Close(title);
            }
        };
        Closing += (_, _) => model.Cancel();
    }
}
