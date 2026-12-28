// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Reviews one generation request and returns only an explicitly accepted draft.</summary>
internal sealed partial class GenerationWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="GenerationWindow"/> class.</summary>
    /// <param name="model">The isolated generation session for the destination editor.</param>
    internal GenerationWindow(GenerationViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        SuggestButton.Click += (_, _) => model.Prepare();
        PreviewButton.Click += (_, _) => model.Prepare();
        SendButton.Click += async (_, _) => await model.SendAsync();
        SaveDefaultsButton.Click += (_, _) => model.SaveDefaults();
        CancelButton.Click += (_, _) => Close();
        UseButton.Click += (_, _) => Accept(model);
        Closing += (_, _) => model.Cancel();
    }

    /// <summary>Closes with the reviewed draft only when the session accepts it.</summary>
    /// <param name="model">The generation session being reviewed.</param>
    private void Accept(GenerationViewModel model)
    {
        var result = model.Accept();
        if (result is not null)
        {
            Close(result);
        }
    }
}
