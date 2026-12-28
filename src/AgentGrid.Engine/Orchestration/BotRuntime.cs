// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Host-owned capabilities used when authorizing and running a bot.</summary>
/// <param name="Host">Execution host.</param>
/// <param name="Trusted">Current pairing membership.</param>
/// <param name="Available">Whether a local installation can take a run.</param>
/// <param name="Limit">Current owner permission ceiling.</param>
/// <param name="Start">Starts the constrained task under the owner's pairing.</param>
/// <param name="Find">Looks up a task during reconciliation.</param>
/// <param name="Clock">Clock used for schedules.</param>
internal sealed record BotRuntime(
    Guid Host,
    Func<string, bool> Trusted,
    Func<string, bool> Available,
    Func<PermissionLevel> Limit,
    Action<TaskRequest, string> Start,
    Func<Guid, ActiveTask?> Find,
    TimeProvider Clock);
