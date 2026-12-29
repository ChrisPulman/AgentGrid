// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Displays two tab groups or the quick-open results.</summary>
internal sealed partial class WorkspaceDock : UserControl
{
    /// <summary>Initializes a new instance of the <see cref="WorkspaceDock"/> class.</summary>
    public WorkspaceDock()
    {
        InitializeComponent();
        Divider.DragCompleted += (_, _) => SaveSize();
        Matches.PropertyChanged += (_, args) =>
        {
            if (args.Property == ItemsControl.ItemsSourceProperty && Matches.ItemCount > 0)
            {
                Matches.SelectedIndex = 0;
            }
        };
    }

    /// <summary>Sets the persisted group widths.</summary>
    /// <param name="board">The current workspace.</param>
    internal void Restore(WorkspaceBoard board)
    {
        var left = board.Active == board.Left || board.Left.Pages.Count > 0 || board.Right.Pages.Count == 0;
        var right = board.Active == board.Right || board.Right.Pages.Count > 0 || board.Left.Pages.Count == 0;
        First.IsVisible = left;
        Second.IsVisible = right;
        Divider.IsVisible = left && right;
        First.ShowOther(!right);
        Second.ShowOther(!left);
        SetWidths(board, left, right);
        Highlight(board);
    }

    /// <summary>Highlights the keyboard target.</summary>
    /// <param name="board">The current workspace.</param>
    internal void Highlight(WorkspaceBoard board)
    {
        First.Highlight(board.Active == board.Left);
        Second.Highlight(board.Active == board.Right);
    }

    /// <summary>Restores the active group's keyboard focus.</summary>
    internal void FocusActive()
    {
        if (DataContext is not WorkspaceBoard { Open: true, Searching: false } board)
        {
            return;
        }

        UpdateLayout();
        (board.Active == board.Left ? First : Second).FocusTabs();
    }

    /// <summary>Captures splitter changes.</summary>
    internal void SaveSize()
    {
        var total = First.Bounds.Width + Second.Bounds.Width;
        if (DataContext is WorkspaceBoard board && total > 0 && Bounds.Height > 0)
        {
            board.Resize(Bounds.Height, Divider.IsVisible ? First.Bounds.Width / total : board.Ratio);
        }
    }

    /// <summary>Moves the current quick-open selection.</summary>
    /// <param name="direction">The signed displacement.</param>
    internal void Step(int direction)
    {
        if (Matches.ItemCount == 0)
        {
            return;
        }

        Matches.SelectedIndex = Math.Clamp(Matches.SelectedIndex + direction, 0, Matches.ItemCount - 1);
        Matches.ScrollIntoView(Matches.SelectedIndex);
    }

    /// <summary>Accepts the highlighted match.</summary>
    /// <returns>Resource preparation.</returns>
    internal async Task AcceptAsync()
    {
        if (DataContext is not WorkspaceBoard board || Matches.SelectedItem is not WorkspaceMatch match)
        {
            return;
        }

        await board.ChooseAsync(match);
        this.FindAncestorOfType<MainWindow>()?.EndQuickOpen();
    }

    /// <summary>Accepts a double-clicked result.</summary>
    /// <param name="sender">The results.</param>
    /// <param name="args">The gesture.</param>
    internal async void OnResult(object? sender, TappedEventArgs args) => await AcceptAsync();

    /// <summary>Collapses the unused column and restores the stored split when both groups are visible.</summary>
    /// <param name="board">Current workspace.</param>
    /// <param name="left">Whether the left group is visible.</param>
    /// <param name="right">Whether the right group is visible.</param>
    private void SetWidths(WorkspaceBoard board, bool left, bool right)
    {
        const int minimum = 265;
        const int dividerWidth = 6;
        Groups.ColumnDefinitions[0].MinWidth = left ? minimum : 0;
        Groups.ColumnDefinitions[2].MinWidth = right ? minimum : 0;
        Groups.ColumnDefinitions[0].Width = left ? new(board.Ratio, GridUnitType.Star) : new(0);
        Groups.ColumnDefinitions[1].Width = new(left && right ? dividerWidth : 0);
        Groups.ColumnDefinitions[2].Width = right ? new(1 - board.Ratio, GridUnitType.Star) : new(0);
    }
}
