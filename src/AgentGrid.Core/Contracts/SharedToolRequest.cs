// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>A revision-checked project capability operation.</summary>
/// <param name="Project">Project identity.</param>
/// <param name="Operation">Requested operation.</param>
/// <param name="Item">Current selection or candidate.</param>
/// <param name="Expected">Previously reviewed revision.</param>
internal sealed record SharedToolRequest(Guid Project, string Operation, SharedTool Item, Guid Expected);
