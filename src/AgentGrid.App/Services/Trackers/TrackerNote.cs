// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Trackers;

/// <summary>Private local state for a single issue.</summary>
/// <param name="Draft">Unsubmitted edit with its original revision.</param>
/// <param name="Worktree">Stable managed checkout identity.</param>
/// <param name="TaskId">Most recently launched task.</param>
internal sealed record TrackerNote(TrackerDraft? Draft, Guid Worktree, Guid TaskId);
