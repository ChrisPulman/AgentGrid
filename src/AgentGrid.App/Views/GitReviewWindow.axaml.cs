// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Hosts the local review without submitting a prompt or changing the selected project.</summary>
internal sealed partial class GitReviewWindow : Window
{
    /// <summary>The pinned location.</summary>
    private readonly GitReviewManager _model;

    /// <summary>Explicit, reviewed actions.</summary>
    private readonly Dictionary<string, Action> _actions;

    /// <summary>Initializes a new instance of the <see cref="GitReviewWindow"/> class.</summary>
    /// <param name="model">The checkout being reviewed.</param>
    internal GitReviewWindow(GitReviewManager model)
    {
        InitializeComponent();
        KeyDown += DialogKeys.Dismiss;
        _model = model;
        DataContext = model;
        _actions = new()
        {
            ["refresh"] = () => _ = model.RefreshAsync(),
            ["origins"] = model.ToggleOrigins,
            ["compare"] = () => _ = model.CompareAsync(),
            ["visual"] = () => _ = model.ShowPairAsync(Pair.ShowPair),
            ["text"] = model.ShowText,
            ["hunks"] = () => _ = model.LoadHunksAsync(),
            ["apply"] = model.ApplyHunk,
            ["commit"] = () => _ = model.PreviewCommitAsync(),
            ["inspect"] = () => _ = model.InspectLeaseAsync(),
            ["push"] = model.Push,
            ["cancel"] = model.Cancel,
        };
        Pair.DetachedFromVisualTree += (_, _) => model.ShowText();
        Opened += (_, _) => _ = model.RefreshAsync();
        Closing += (_, args) => args.Cancel = model.Busy;
        Closed += (_, _) => Pair.Clear();
    }

    /// <summary>Routes the clicked button to the corresponding command.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal void OnAction(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string key } && (!_model.Busy || key == "cancel") && _actions.TryGetValue(key, out var action))
        {
            action();
        }
    }
}
