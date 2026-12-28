// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>Stores the explicit checkout preference with its retained evidence.</summary>
/// <param name="Enabled">Whether collection is permitted.</param>
/// <param name="Events">The retained observations in insertion order.</param>
internal sealed record OriginStoreState(bool Enabled, OriginEvent[] Events);
