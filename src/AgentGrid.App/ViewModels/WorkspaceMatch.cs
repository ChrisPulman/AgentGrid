// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>A quick-open result referencing a project, an open page or a new resource.</summary>
/// <param name="Category">The result type.</param>
/// <param name="Label">The displayed path or name.</param>
/// <param name="Project">The project to select.</param>
/// <param name="Page">The open page to focus.</param>
/// <param name="Tab">The new resource to display.</param>
internal sealed record WorkspaceMatch(string Category, string Label, ProjectViewModel? Project = null, WorkspacePage? Page = null, WorkspaceTab? Tab = null);
