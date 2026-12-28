// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Observes new public tool steps without reading their content aloud.</summary>
internal sealed class ToolAnnouncementTracker : IDisposable
{
    /// <summary>The selected conversation.</summary>
    private readonly ThreadViewModel _thread;

    /// <summary>Receives a content-free announcement.</summary>
    private readonly Action<string> _announce;

    /// <summary>The observed lane subscriptions.</summary>
    private readonly Dictionary<LaneViewModel, ToolAnnouncementLane> _lanes = [];

    /// <summary>The monotonic announcement number across all lanes.</summary>
    private int _number;

    /// <summary>Initializes a new instance of the <see cref="ToolAnnouncementTracker"/> class.</summary>
    /// <param name="thread">The selected conversation.</param>
    /// <param name="announce">Receives safe announcements.</param>
    internal ToolAnnouncementTracker(ThreadViewModel thread, Action<string> announce)
    {
        _thread = thread;
        _announce = announce;
        _thread.Lanes.CollectionChanged += OnLanesChanged;
        Synchronize();
    }

    /// <summary>Releases every subscription when the view stops showing this conversation.</summary>
    public void Dispose()
    {
        _thread.Lanes.CollectionChanged -= OnLanesChanged;
        foreach (var lane in _lanes.Values)
        {
            lane.Dispose();
        }

        _lanes.Clear();
    }

    /// <summary>Observes newly delegated lanes and releases removed lanes.</summary>
    /// <param name="sender">The lane collection.</param>
    /// <param name="args">The change.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnLanesChanged(object? sender, NotifyCollectionChangedEventArgs args) => Synchronize();

    /// <summary>Reconciles subscriptions without replaying existing steps.</summary>
    private void Synchronize()
    {
        var removed = new List<LaneViewModel>();
        foreach (var pair in _lanes)
        {
            if (_thread.Lanes.Contains(pair.Key))
            {
                continue;
            }

            pair.Value.Dispose();
            removed.Add(pair.Key);
        }

        foreach (var lane in removed)
        {
            _ = _lanes.Remove(lane);
        }

        foreach (var lane in _thread.Lanes)
        {
            if (_lanes.TryGetValue(lane, out _))
            {
                continue;
            }

            _lanes.Add(lane, new(lane, lane == _thread.Main, Announce));
        }
    }

    /// <summary>Ignores historical conversations.</summary>
    /// <param name="text">The safe announcement.</param>
    private void Announce(string text)
    {
        if (_thread.IsHistory)
        {
            return;
        }

        _number++;
        _announce($"Tool call {_number.ToString(CultureInfo.InvariantCulture)} in {text}.");
    }
}
