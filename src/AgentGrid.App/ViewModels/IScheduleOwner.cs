// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Starts scheduled tasks and keeps them.</summary>
internal interface IScheduleOwner
{
    /// <summary>Starts a task.</summary>
    /// <param name="task">The task.</param>
    /// <returns>Why it cannot start now, or an empty string when it has started.</returns>
    string Run(ScheduledTask task);

    /// <summary>Remembers the tasks.</summary>
    /// <param name="tasks">All tasks.</param>
    void SaveSchedule(ScheduledTask[] tasks);
}
