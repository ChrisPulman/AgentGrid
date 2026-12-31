// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Specialized;
using System.ComponentModel;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Integrates the workspace with the conversation and its keyboard navigation.</summary>
internal sealed partial class MainWindow
{
    /// <summary>The visible workspace.</summary>
    private WorkspaceBoard? _board;

    /// <summary>Dismisses quick open after a result is accepted.</summary>
    internal void EndQuickOpen()
    {
        _board?.StopSearch();
        QuickOpen.Clear();
        Dock.FocusActive();
    }

    /// <summary>Shows the project choices before opening a project-specific workspace tab.</summary>
    internal void ChooseWorkspaceProject()
    {
        if (DataContext is not MainViewModel main)
        {
            return;
        }

        main.Panel.Open();
        Dispatcher.UIThread.Post(
            static state =>
            {
                var owner = (MainWindow)state!;
                if (!owner.IsVisible || owner.DataContext is not MainViewModel { Projects.Selected.IsNone: true } model)
                {
                    return;
                }

                if (model.Projects.Items.Count > 1)
                {
                    owner.Wide.ProjectSelector.IsDropDownOpen = true;
                }
                else
                {
                    model.Projects.Finder.Open();
                    owner.Wide.OpenProject.Flyout?.ShowAt(owner.Wide.OpenProject);
                }
            },
            this,
            DispatcherPriority.Loaded);
    }

    /// <summary>Shows or hides the workspace.</summary>
    /// <param name="sender">The toggle.</param>
    /// <param name="args">The click.</param>
    internal void OnToggleBoard(object? sender, RoutedEventArgs args)
    {
        _board?.StopSearch();
        _board?.Toggle();
        Dock.FocusActive();
    }

    /// <summary>Creates an idle terminal tab.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnBoardTerminal(object? sender, RoutedEventArgs args) => await AddPageAsync("terminal");

    /// <summary>Creates a project changes tab.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="args">The click.</param>
    internal async void OnBoardDiff(object? sender, RoutedEventArgs args) => await AddPageAsync("diff");

    /// <summary>Starts searching on focus.</summary>
    /// <param name="sender">The input.</param>
    /// <param name="args">The event.</param>
    internal async void OnQuickFocus(object? sender, RoutedEventArgs args)
    {
        if (_board is { } board)
        {
            await board.SearchAsync(QuickOpen.Text ?? string.Empty);
        }
    }

    /// <summary>Searches while the user types.</summary>
    /// <param name="sender">The input.</param>
    /// <param name="args">The edit.</param>
    internal async void OnBoardQuery(object? sender, TextChangedEventArgs args)
    {
        if (_board is { Searching: true } board)
        {
            await board.SearchAsync(QuickOpen.Text ?? string.Empty);
        }
    }

    /// <summary>Protects commands owned by the focused control before global dispatch.</summary>
    /// <param name="args">The tunneled key press.</param>
    /// <returns>Whether to leave the key to its focused control.</returns>
    private static bool OwnsLocalGesture(KeyEventArgs args)
    {
        if (args.Source is not Control source)
        {
            return false;
        }

        return args.Key switch
        {
            Key.F2 when args.KeyModifiers == KeyModifiers.None =>
                source.DataContext is ThreadViewModel && source.FindAncestorOfType<TaskListView>() is not null,
            Key.S when args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta =>
                source.FindAncestorOfType<CodeEditor>(includeSelf: true) is not null
                || source.FindAncestorOfType<DocumentPreview>(includeSelf: true)?.DataContext is WorkspaceResource { Table: true },
            _ => false,
        };
    }

    /// <summary>Connects the layout, focus and keyboard handlers.</summary>
    private void InitializeWorkspace()
    {
        Dock.DataContextChanged += (_, _) => BindBoard(Dock.DataContext as WorkspaceBoard);
        Closed += (_, _) => BindBoard(null);
        Opened += (_, _) => Dock.FocusActive();
        BoardHeight.DragCompleted += (_, _) => Dock.SaveSize();
        WorkspaceRows.SizeChanged += (_, _) => FitBoard();
        AddHandler(KeyDownEvent, OnBoardKey, RoutingStrategies.Tunnel);
    }

    /// <summary>Observes only the current project.</summary>
    /// <param name="board">The incoming board.</param>
    private void BindBoard(WorkspaceBoard? board)
    {
        if (_board is not null)
        {
            _board.PropertyChanged -= OnBoardChanged;
            _board.Left.Pages.CollectionChanged -= OnBoardPagesChanged;
            _board.Right.Pages.CollectionChanged -= OnBoardPagesChanged;
            _board.StopSearch();
        }

        _board = board;
        if (board is null)
        {
            return;
        }

        QuickOpen.Clear();
        board.PropertyChanged += OnBoardChanged;
        board.Left.Pages.CollectionChanged += OnBoardPagesChanged;
        board.Right.Pages.CollectionChanged += OnBoardPagesChanged;
        Dock.Restore(board);
        FitBoard();
        if (board.Open)
        {
            Dispatcher.UIThread.Post(Dock.FocusActive);
        }
    }

    /// <summary>Applies the requested height within the available window.</summary>
    private void FitBoard()
    {
        const int chatHeight = 240;
        const int minimum = 120;
        var row = WorkspaceRows.RowDefinitions[2];
        var open = _board is { Open: true };
        var limit = Math.Max(minimum, WorkspaceRows.Bounds.Height - chatHeight);
        row.MinHeight = open ? minimum : 0;
        row.MaxHeight = limit;
        row.Height = new(open ? Math.Min(_board!.Height, limit) : 0);
        ButtonPresentation.Set(ToggleBoard, open ? "Hide panes" : "Workspace", open ? "Glyph-view-dashboard-outline" : "Glyph-view-dashboard");
    }

    /// <summary>Reflects expansion and the destination of keyboard actions.</summary>
    /// <param name="sender">The active board.</param>
    /// <param name="args">The changed property.</param>
    private void OnBoardChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceBoard.Open))
        {
            FitBoard();
        }
        else if (args.PropertyName == nameof(WorkspaceBoard.Active) && _board is not null)
        {
            Dock.Restore(_board);
        }
    }

    /// <summary>Reclaims the width of an unused group after pages change.</summary>
    /// <param name="sender">The current group's pages.</param>
    /// <param name="args">The collection change.</param>
    private void OnBoardPagesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_board is { } board)
        {
            Dock.Restore(board);
        }
    }

    /// <summary>Adds a built-in tab without launching commands.</summary>
    /// <param name="kind">The resource kind.</param>
    /// <returns>Resource initialization.</returns>
    private async Task AddPageAsync(string kind)
    {
        if (_board is not { } board)
        {
            return;
        }

        if (DataContext is MainViewModel { Projects.Selected.IsNone: true })
        {
            board.StopSearch();
            ChooseWorkspaceProject();
            return;
        }

        EndQuickOpen();
        await board.AddAsync(new(kind, string.Empty));
        Dock.FocusActive();
    }

    /// <summary>Routes workspace keys without intercepting confirmation or settings controls.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The key.</param>
    private async void OnBoardKey(object? sender, KeyEventArgs args)
    {
        if (DataContext is not MainViewModel { Settings.IsOpen: false, Confirm.IsOpen: false, Inbox.IsOpen: false } main)
        {
            return;
        }

        // A live PTY owns its key sequences. Keep Command shortcuts available on macOS.
        if (args.Source is TerminalSurface && (args.KeyModifiers & KeyModifiers.Meta) == 0)
        {
            return;
        }

        if (OwnsLocalGesture(args))
        {
            return;
        }

        if (_bindings.TryGetValue((args.Key, args.KeyModifiers), out var mapped))
        {
            args.Handled = RunShortcut(main, mapped);
        }
        else if (_board is { Searching: true })
        {
            await SearchKeyAsync(args);
        }
    }

    /// <summary>Moves between groups or transfers the selected tab.</summary>
    /// <param name="command">The resolved command.</param>
    /// <returns>Whether the board accepted this command.</returns>
    private bool NavigateBoard(ShortcutCommand command)
    {
        if (_board is not { Open: true } board)
        {
            return false;
        }

        var target = command is ShortcutCommand.FocusLeft or ShortcutCommand.MoveLeft ? board.Left : board.Right;
        if (command is ShortcutCommand.MoveLeft or ShortcutCommand.MoveRight && target != board.Active)
        {
            board.Move();
        }
        else
        {
            board.Activate(target);
        }

        Dock.FocusActive();
        return true;
    }

    /// <summary>Handles quick-open list navigation.</summary>
    /// <param name="args">The original key.</param>
    /// <returns>The selection task.</returns>
    private async Task SearchKeyAsync(KeyEventArgs args)
    {
        if (!QuickOpen.IsFocused && !Dock.IsKeyboardFocusWithin)
        {
            return;
        }

        args.Handled = args.Key is Key.Down or Key.Up or Key.Enter or Key.Escape;
        switch (args.Key)
        {
            case Key.Up or Key.Down:
                {
                    Dock.Step(args.Key == Key.Down ? 1 : -1);
                    break;
                }

            case Key.Enter:
                {
                    await Dock.AcceptAsync();
                    break;
                }

            case Key.Escape:
                {
                    EndQuickOpen();
                    break;
                }

            default:
                return;
        }
    }
}
