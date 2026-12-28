// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes one effective setting.</summary>
/// <param name="Name">The stable setting key.</param>
/// <param name="Value">The effective value.</param>
/// <param name="Source">The winning source.</param>
/// <param name="Locked">Whether lower-priority changes are blocked.</param>
/// <param name="Detail">An explanation of precedence.</param>
internal sealed record ManagedSetting(string Name, string Value, string Source, bool Locked, string Detail);
