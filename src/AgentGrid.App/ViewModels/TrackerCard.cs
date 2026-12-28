// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Trackers;

namespace AgentGrid.App.ViewModels;

/// <summary>Shares selection feedback between the board and list.</summary>
/// <param name="item">Remote issue snapshot.</param>
internal sealed class TrackerCard(TrackerItem item) : ViewModel
{
    /// <summary>Gets the issue.</summary>
    public TrackerItem Item { get; } = item;

    /// <summary>Gets or sets whether the inspector is showing this issue.</summary>
    public bool Active { get; set => Set(ref field, value); }
}
