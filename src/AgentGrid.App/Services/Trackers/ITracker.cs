// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>Reads one scope and applies a reviewed change.</summary>
internal interface ITracker
{
    /// <summary>Reads the visible issues in one target.</summary>
    /// <param name="account">Explicit scope.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The board snapshot.</returns>
    Task<TrackerItem[]> ReadAsync(TrackerAccount account, CancellationToken token);

    /// <summary>Checks the revision and applies a single approved write.</summary>
    /// <param name="account">Explicit scope.</param>
    /// <param name="draft">Reviewed issue.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The updated issue.</returns>
    Task<TrackerItem> WriteAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token);
}
