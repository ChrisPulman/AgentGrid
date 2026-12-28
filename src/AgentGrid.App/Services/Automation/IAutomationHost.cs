// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Automation;

/// <summary>Performs task-specific prechecks and session reuse through the authenticated host.</summary>
internal interface IAutomationHost
{
    /// <summary>Checks the pinned checkout for pending changes.</summary>
    /// <param name="request">Task settings.</param>
    /// <returns>Empty for a clean checkout or a reason.</returns>
    Task<string> CheckCleanAsync(TaskRequest request);

    /// <summary>Starts a task with optional conversation continuity.</summary>
    /// <param name="request">Pinned settings.</param>
    /// <param name="previous">Last successful task in this route and issue.</param>
    /// <returns>Whether the host accepted the request.</returns>
    bool Submit(TaskRequest request, Guid previous);
}
