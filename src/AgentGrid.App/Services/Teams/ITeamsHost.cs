// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Teams;

/// <summary>Operations that must be performed on the Master UI thread.</summary>
internal interface ITeamsHost
{
    /// <summary>Lists available configured projects.</summary>
    /// <returns>Projects with stable identifiers.</returns>
    TeamsProject[] Projects();

    /// <summary>Submits work using the configured project profiles.</summary>
    /// <param name="project">Selected project.</param>
    /// <param name="prompt">User request.</param>
    /// <param name="memory">Allow project task memory.</param>
    /// <param name="previous">Completed predecessor or empty.</param>
    /// <returns>New task identifier.</returns>
    Guid Start(Guid project, string prompt, bool memory, Guid previous);

    /// <summary>Reads a task created through this session.</summary>
    /// <param name="task">Task identifier.</param>
    /// <returns>Current state or unavailable.</returns>
    TeamsProgress? Inspect(Guid task);

    /// <summary>Steers the orchestrator about an active assignment.</summary>
    /// <param name="task">Task identifier.</param>
    /// <param name="lane">Worker number or zero for the project.</param>
    /// <param name="message">User text.</param>
    /// <returns>Whether the message was accepted.</returns>
    bool Steer(Guid task, int lane, string message);

    /// <summary>Resolves one specific outstanding permission.</summary>
    /// <param name="task">Task identifier.</param>
    /// <param name="approvalId">Question identifier.</param>
    /// <param name="allow">User decision.</param>
    /// <returns>Whether the decision was accepted.</returns>
    bool Decide(Guid task, string approvalId, bool allow);
}
