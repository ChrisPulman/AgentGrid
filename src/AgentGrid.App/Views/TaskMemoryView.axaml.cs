// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AgentGrid.App.Views;

/// <summary>Shows selected task memory review and explicit deletion confirmation.</summary>
internal sealed partial class TaskMemoryView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="TaskMemoryView"/> class.</summary>
    public TaskMemoryView()
    {
        InitializeComponent();
        MemoryActivity.PropertyChanged += OnFeedback;
        MemoryResult.PropertyChanged += OnFeedback;
        MemoryGuidance.PropertyChanged += OnFeedback;
    }

    /// <summary>Searches without moving keyboard focus away from the query.</summary>
    /// <param name="sender">The query field.</param>
    /// <param name="args">The pressed key.</param>
    internal async void OnSearchKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || args.KeyModifiers != KeyModifiers.None
            || DataContext is not TaskMemoryViewModel { CanManage: true, IsBusy: false } memory)
        {
            return;
        }

        args.Handled = true;
        await memory.SearchAsync();
    }

    /// <summary>Reveals completed operations and validation feedback without stealing keyboard focus.</summary>
    /// <param name="sender">The feedback control.</param>
    /// <param name="args">The changed property.</param>
    private void OnFeedback(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == TextBlock.TextProperty || (args.Property == IsVisibleProperty && sender == MemoryActivity && !MemoryActivity.IsVisible))
        {
            MemoryDetails.Offset = default;
        }
    }
}
