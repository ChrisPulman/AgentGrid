// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Is what comes after a task. Its orchestrator starts the first one by itself when the task is done.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Tasks">What to do next, in this order.</param>
internal sealed record TaskQueue(Guid TaskId, QueuedTask[] Tasks);
