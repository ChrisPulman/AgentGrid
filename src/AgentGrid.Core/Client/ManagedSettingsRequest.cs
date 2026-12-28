// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>Selects a project and workspace for read-only inspection.</summary>
/// <param name="Project">Project identity.</param>
/// <param name="Folder">Selected workspace.</param>
internal sealed record ManagedSettingsRequest(Guid Project, string Folder);
