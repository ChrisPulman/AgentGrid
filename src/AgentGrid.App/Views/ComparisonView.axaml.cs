// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Offers an inline, keyboard accessible review of independent agent candidates.</summary>
internal sealed partial class ComparisonView : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="ComparisonView"/> class.</summary>
    public ComparisonView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown);
        Results.SizeChanged += OnResultsSized;
    }

    /// <summary>Shows or hides the comparison without discarding candidate tasks.</summary>
    /// <param name="sender">The toggle button.</param>
    /// <param name="args">The click.</param>
    internal void OnToggle(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ComparisonViewModel model)
        {
            return;
        }

        model.Toggle();
        UpdateLayout();
        if (model.IsOpen && !model.HasRun)
        {
            _ = ComparisonPrompt.Focus();
        }
        else
        {
            RestoreFocus();
        }
    }

    /// <summary>Runs the common prompt with the selected agents.</summary>
    /// <param name="sender">The start button.</param>
    /// <param name="args">The click.</param>
    internal async void OnStart(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ComparisonViewModel { IsBusy: false } model)
        {
            return;
        }

        await model.StartAsync();
    }

    /// <summary>Prepares another comparison while preserving existing worktrees.</summary>
    /// <param name="sender">The new comparison button.</param>
    /// <param name="args">The click.</param>
    internal void OnNewComparison(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ComparisonViewModel { IsBusy: false } model)
        {
            return;
        }

        model.NewComparison();
        UpdateLayout();
        _ = ComparisonPrompt.Focus();
    }

    /// <summary>Refreshes the candidate's reviewed diff and verification.</summary>
    /// <param name="sender">The candidate refresh button.</param>
    /// <param name="args">The click.</param>
    internal async void OnRefresh(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ComparisonViewModel { IsBusy: false }
            && sender is Control { DataContext: CandidateViewModel { IsBusy: false } candidate })
        {
            await candidate.RefreshAsync();
        }
    }

    /// <summary>Applies a candidate after the user expands and confirms the selection.</summary>
    /// <param name="sender">The explicit confirmation button.</param>
    /// <param name="args">The click.</param>
    internal async void OnApply(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ComparisonViewModel { IsBusy: false }
            || sender is not Control { DataContext: CandidateViewModel { IsBusy: false, CanApply: true } candidate } control)
        {
            return;
        }

        if (control.FindAncestorOfType<Expander>() is { } confirmation)
        {
            confirmation.IsExpanded = false;
        }

        await candidate.ApplyAsync();
    }

    /// <summary>Opens the candidate task for inspection or worktree cleanup.</summary>
    /// <param name="sender">The candidate visit button.</param>
    /// <param name="args">The click.</param>
    internal void OnVisit(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ComparisonViewModel { IsBusy: false }
            && sender is Control { DataContext: CandidateViewModel { IsBusy: false, HasThread: true } candidate })
        {
            candidate.Visit();
        }
    }

    /// <summary>Fits two alternatives into the available pane before using horizontal scrolling.</summary>
    /// <param name="sender">The results viewport.</param>
    /// <param name="args">The available size.</param>
    private void OnResultsSized(object? sender, SizeChangedEventArgs args)
    {
        const double Columns = 2;
        const double Gap = 14;
        const double Minimum = 288;
        const double Maximum = 520;
        Resources["ComparisonColumnWidth"] = Math.Clamp(Math.Floor((args.NewSize.Width - Gap) / Columns), Minimum, Maximum);
    }

    /// <summary>Returns to the action that opened this view.</summary>
    private void RestoreFocus()
    {
        var thread = this.FindAncestorOfType<ThreadView>();
        _ = thread?.FindControl<BranchView>("BranchActions")?.FindControl<Button>("CompareAgents")?.Focus();
    }

    /// <summary>Returns keyboard focus to the toggle when closing with Escape.</summary>
    /// <param name="sender">The comparison view.</param>
    /// <param name="args">The key.</param>
    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape || DataContext is not ComparisonViewModel { IsOpen: true } model)
        {
            return;
        }

        model.Toggle();
        args.Handled = true;
        RestoreFocus();
    }
}
