// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>One historical or active bot execution.</summary>
/// <param name="BotId">Service identity.</param>
/// <param name="TaskId">Orchestrator task.</param>
/// <param name="Started">Time of dispatch.</param>
/// <param name="Caller">Public pairing fingerprint.</param>
/// <param name="Workspace">Isolated worktree for review or takeover.</param>
/// <param name="Status">Most recent outcome.</param>
/// <param name="Active">Whether the task still runs.</param>
internal sealed record BotRun(Guid BotId, Guid TaskId, DateTimeOffset Started, string Caller, string Workspace, string Status, bool Active);
