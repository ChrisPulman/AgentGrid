// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Searches across the explicitly connected board snapshots.</summary>
internal sealed class TrackerOverview : ViewModel
{
    /// <summary>Loaded boards.</summary>
    private readonly TrackerBoard[] _boards;

    /// <summary>Initializes a new instance of the <see cref="TrackerOverview"/> class.</summary>
    /// <param name="boards">Available connections.</param>
    internal TrackerOverview(TrackerBoard[] boards)
    {
        _boards = boards;
        Find();
    }

    /// <summary>Gets the matching issues.</summary>
    public TrackerMatch[] Matches { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the common search query.</summary>
    public string Search
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Find();
            }
        }
    } = string.Empty;

    /// <summary>Searches all connected trackers without changing individual filters.</summary>
    private void Find()
    {
        List<TrackerMatch> items = [];
        foreach (var board in _boards)
        {
            if (board.Connected && !board.Busy)
            {
                foreach (var item in board.Find(Search))
                {
                    items.Add(new(board, item));
                }
            }
        }

        Matches = [.. items];
    }
}
