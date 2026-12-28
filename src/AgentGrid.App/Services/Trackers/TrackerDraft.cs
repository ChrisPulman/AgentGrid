// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>A proposed edit or a new issue with no identifier.</summary>
/// <param name="Id">Stable provider identifier.</param>
/// <param name="Title">Issue summary.</param>
/// <param name="Body">Issue description.</param>
/// <param name="Revision">Original provider revision.</param>
internal sealed record TrackerDraft(string Id, string Title, string Body, string Revision);
