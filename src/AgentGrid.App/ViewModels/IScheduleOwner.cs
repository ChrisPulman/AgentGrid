// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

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
    /// <param name="isChanged">Whether the user has changed them, so that the hosts have to know. Otherwise a host has told something about them.</param>
    void SaveSchedule(ScheduledTask[] tasks, bool isChanged);

    /// <summary>Finds the host that starts a task when it is due.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The host, or <see langword="null"/> when no orchestrator can lead the task.</returns>
    HostViewModel? FindDuty(ScheduledTask task);
}
