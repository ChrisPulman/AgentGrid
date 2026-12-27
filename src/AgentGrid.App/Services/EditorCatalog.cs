// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>The initial project and task list.</summary>
/// <param name="Projects">Local projects.</param>
/// <param name="Tasks">Known project tasks.</param>
internal sealed record EditorCatalog(EditorProject[] Projects, EditorTask[] Tasks);
