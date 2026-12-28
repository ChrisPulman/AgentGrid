// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>One versioned remote issue.</summary>
/// <param name="Id">Stable provider identifier.</param>
/// <param name="Key">Display key.</param>
/// <param name="Title">Issue summary.</param>
/// <param name="Body">Issue description.</param>
/// <param name="Status">Current workflow state.</param>
/// <param name="Revision">Original provider revision.</param>
/// <param name="Url">Issue web address.</param>
internal sealed record TrackerItem(string Id, string Key, string Title, string Body, string Status, string Revision, string Url)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Key} · {Title}";
}
