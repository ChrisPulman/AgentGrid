// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Managed;

/// <summary>Contains one bounded settings document from a known source.</summary>
/// <param name="Source">Source label assigned by the host.</param>
/// <param name="Json">The owner's or project's document.</param>
/// <param name="Remote">Whether expiry is mandatory.</param>
internal sealed record ManagedLayer(string Source, string Json, bool Remote = false);
