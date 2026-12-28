// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>The outcome of an authenticated project capability operation.</summary>
/// <param name="Success">Whether the operation succeeded.</param>
/// <param name="Status">Owner-facing outcome.</param>
/// <param name="Items">Current inventory or tested candidate.</param>
internal sealed record SharedToolReply(bool Success, string Status, SharedTool[] Items);
