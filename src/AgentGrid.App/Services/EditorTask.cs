// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>An editor-visible task.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="ProjectId">Its project.</param>
/// <param name="Title">Its title.</param>
internal sealed record EditorTask(Guid TaskId, Guid ProjectId, string Title);
