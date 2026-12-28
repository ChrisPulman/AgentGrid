// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Describes one restorable workspace tab without storing terminal contents.</summary>
/// <param name="Kind">The supported tab kind.</param>
/// <param name="Target">A project-relative file, safe web address, or empty target.</param>
/// <param name="Pinned">Whether the user pinned this tab.</param>
internal sealed record WorkspaceTab(string Kind, string Target, bool Pinned = false);
