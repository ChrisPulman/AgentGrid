// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Trackers;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Switches between isolated service connections for one project.</summary>
internal sealed partial class TrackerWindow : Window
{
    /// <summary>Transport without ambient credentials or redirects.</summary>
    private static readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Independent editor and account per service.</summary>
    private readonly TrackerBoard[] _boards;

    /// <summary>Initializes a new instance of the <see cref="TrackerWindow"/> class.</summary>
    /// <param name="main">Owner.</param>
    /// <param name="project">Pinned project.</param>
    /// <param name="client">Optional isolated transport.</param>
    internal TrackerWindow(MainViewModel main, ProjectInfo project, HttpClient? client = null)
    {
        var http = new TrackerHttp(client ?? _client);
        _boards =
        [
            new(main, project, TrackerKind.GitHub, new GitHubTracker(http)),
            new(main, project, TrackerKind.Linear, new LinearTracker(http)),
            new(main, project, TrackerKind.JiraCloud, new JiraTracker(http)),
            new(main, project, TrackerKind.JiraServer, new JiraTracker(http)),
        ];
        InitializeComponent();
        Services.ItemsSource = _boards;
        Services.SelectedIndex = 0;
        Closed += (_, _) =>
        {
            foreach (var board in _boards)
            {
                board.Dispose();
            }
        };
    }

    /// <summary>Switches to a distinct editor.</summary>
    /// <param name="sender">Service picker.</param>
    /// <param name="args">Selection.</param>
    internal void OnService(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { SelectedItem: TrackerBoard board })
        {
            DataContext = board;
        }
    }

    /// <summary>Opens a card or list row.</summary>
    /// <param name="sender">Issue button.</param>
    /// <param name="args">Click.</param>
    internal void OnItem(object? sender, RoutedEventArgs args)
    {
        if (DataContext is TrackerBoard board && sender is Button { DataContext: TrackerCard card })
        {
            try
            {
                board.Select(card.Item);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                board.Failed(error);
            }
        }
    }

    /// <summary>Shows the combined planning list.</summary>
    /// <param name="sender">Toolbar action.</param>
    /// <param name="args">Click.</param>
    internal void OnOverview(object? sender, RoutedEventArgs args)
    {
        Overview.DataContext = new TrackerOverview(_boards);
        Planning.IsVisible = false;
        Overview.IsVisible = true;
    }

    /// <summary>Returns to the last editor.</summary>
    /// <param name="sender">Back action.</param>
    /// <param name="args">Click.</param>
    internal void OnBack(object? sender, RoutedEventArgs args)
    {
        Overview.IsVisible = false;
        Overview.DataContext = null;
        Planning.IsVisible = true;
    }

    /// <summary>Opens a match on its original account.</summary>
    /// <param name="sender">Search result.</param>
    /// <param name="args">Click.</param>
    internal void OnMatch(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: TrackerMatch match })
        {
            return;
        }

        OnBack(sender, args);
        Services.SelectedItem = match.Owner;
        try
        {
            match.Owner.Select(match.Item);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            match.Owner.Failed(error);
        }
    }

    /// <summary>Runs a requested action.</summary>
    /// <param name="sender">Command button.</param>
    /// <param name="args">Click.</param>
    internal async void OnAction(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not TrackerBoard board || sender is not Button { Tag: string action })
        {
            return;
        }

        try
        {
            if (action == "Read")
            {
                await board.RefreshAsync();
                return;
            }

            Apply(board, action);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            board.Failed(error);
        }
    }

    /// <summary>Applies an editor command.</summary>
    /// <param name="board">Selected editor.</param>
    /// <param name="action">Command name.</param>
    private static void Apply(TrackerBoard board, string action)
    {
        switch (action)
        {
            case "Clear":
                {
                    board.Clear();
                    break;
                }

            case "New":
                {
                    board.Select(null);
                    break;
                }

            case "Save":
                {
                    board.SaveDraft(false);
                    break;
                }

            case "Discard":
                {
                    board.SaveDraft(true);
                    break;
                }

            case "Review":
                {
                    board.ReviewWrite();
                    break;
                }

            case "Task":
                {
                    board.ReviewTask();
                    break;
                }

            case "Link":
                {
                    board.SaveLink(false);
                    break;
                }

            case "Unlink":
                {
                    board.SaveLink(true);
                    break;
                }
        }
    }
}
