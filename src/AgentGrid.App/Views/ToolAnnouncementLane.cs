// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;

namespace AgentGrid.App.Views;

/// <summary>Tracks appended steps in one lane while suppressing initial transcript replay.</summary>
internal sealed class ToolAnnouncementLane : IDisposable
{
    /// <summary>The observed lane.</summary>
    private readonly LaneViewModel _lane;

    /// <summary>Whether this is the orchestrator.</summary>
    private readonly bool _isMain;

    /// <summary>Receives content-free announcements.</summary>
    private readonly Action<string> _announce;

    /// <summary>The last observed text for each step group.</summary>
    private readonly Dictionary<StepsItem, string> _steps = [];

    /// <summary>The provider-native child subscriptions.</summary>
    private readonly ToolAnnouncementChildren _children;

    /// <summary>Initializes a new instance of the <see cref="ToolAnnouncementLane"/> class.</summary>
    /// <param name="lane">The observed lane.</param>
    /// <param name="isMain">Whether this is the orchestrator.</param>
    /// <param name="announce">Receives safe announcements.</param>
    internal ToolAnnouncementLane(LaneViewModel lane, bool isMain, Action<string> announce)
    {
        _lane = lane;
        _isMain = isMain;
        _announce = announce;
        _children = new(lane.NativeChildren, () => _announce("native subagent"));
        Synchronize(false);
        _lane.Items.CollectionChanged += OnItemsChanged;
    }

    /// <summary>Releases collection and step subscriptions.</summary>
    public void Dispose()
    {
        _lane.Items.CollectionChanged -= OnItemsChanged;
        _children.Dispose();
        foreach (var item in _steps.Keys)
        {
            item.PropertyChanged -= OnStepChanged;
        }

        _steps.Clear();
    }

    /// <summary>Tracks newly added groups and releases removed groups.</summary>
    /// <param name="sender">The transcript.</param>
    /// <param name="args">The change.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs args) => Synchronize(args.Action == NotifyCollectionChangedAction.Add);

    /// <summary>Reconciles transcript subscriptions.</summary>
    /// <param name="announceNew">Whether newly populated groups should be announced.</param>
    private void Synchronize(bool announceNew)
    {
        var removed = new List<StepsItem>();
        foreach (var item in _steps.Keys)
        {
            if (_lane.Items.Contains(item))
            {
                continue;
            }

            item.PropertyChanged -= OnStepChanged;
            removed.Add(item);
        }

        foreach (var item in removed)
        {
            _ = _steps.Remove(item);
        }

        foreach (var item in _lane.Items)
        {
            if (item is not StepsItem steps || !_steps.TryAdd(steps, steps.Text))
            {
                continue;
            }

            steps.PropertyChanged += OnStepChanged;
            if (announceNew && steps.Text.Length > 0)
            {
                Announce();
            }
        }
    }

    /// <summary>Announces each actual text change once, ignoring expansion and reasoning.</summary>
    /// <param name="sender">The step group.</param>
    /// <param name="args">The changed property.</param>
    private void OnStepChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(StepsItem.Text) || sender is not StepsItem steps || !_steps.TryGetValue(steps, out var previous))
        {
            return;
        }

        _steps[steps] = steps.Text;
        if (steps.Text.Length > 0 && steps.Text != previous)
        {
            Announce();
        }
    }

    /// <summary>Uses only a generated count and a fixed lane label.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Announce() => _announce(_isMain ? "orchestrator" : "sub-task");
}
