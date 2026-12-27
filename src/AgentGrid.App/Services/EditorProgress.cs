// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A progress frame.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="State">Its current state.</param>
/// <param name="IsActive">Whether it still works.</param>
/// <param name="Changes">Current working tree changes, which can include pre-existing edits.</param>
internal sealed record EditorProgress(Guid TaskId, string State, bool IsActive, EditorLocation[] Changes);
