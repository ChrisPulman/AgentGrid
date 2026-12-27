// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>An installed agent offered to automation.</summary>
/// <param name="InstallationId">The identifier accepted by submit.</param>
/// <param name="Name">The display name.</param>
/// <param name="Usable">Whether the host can use this installation.</param>
internal sealed record TaskCatalogEntry(string InstallationId, string Name, bool Usable);
