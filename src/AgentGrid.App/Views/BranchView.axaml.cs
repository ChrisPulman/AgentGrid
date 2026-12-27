// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Offers keyboard accessible independent conversation experiments.</summary>
internal sealed partial class BranchView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="BranchView"/> class.</summary>
    public BranchView()
    {
        InitializeComponent();
        BranchConversation.Click += OnOpen;
        VisitSource.Click += OnVisit;
        CleanupWorktree.Click += OnCleanup;
        StartBranch.Click += OnStart;
        CancelBranch.Click += OnCancel;
    }

    /// <summary>Shows the source turns.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private void OnOpen(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not BranchViewModel model)
        {
            return;
        }

        model.Open();
        _ = SourceTurn.Focus();
    }

    /// <summary>Starts the requested experiment.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private async void OnStart(object? sender, RoutedEventArgs args)
    {
        if (DataContext is BranchViewModel model)
        {
            await model.StartAsync();
        }
    }

    /// <summary>Closes the editable form.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private void OnCancel(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not BranchViewModel model)
        {
            return;
        }

        model.IsOpen = false;
        _ = BranchConversation.Focus();
    }

    /// <summary>Visits the source conversation.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnVisit(object? sender, RoutedEventArgs args) => (DataContext as BranchViewModel)?.Visit?.Invoke();

    /// <summary>Removes an unchanged worktree.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    private async void OnCleanup(object? sender, RoutedEventArgs args)
    {
        if (DataContext is BranchViewModel model)
        {
            await model.CleanupAsync();
        }
    }
}
