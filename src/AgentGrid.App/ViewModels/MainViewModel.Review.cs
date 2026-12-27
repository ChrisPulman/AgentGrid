// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Routes confirmed diff feedback to the selected task.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Captures only a task belonging to the reviewed project.</summary>
    /// <param name="project">The reviewed project.</param>
    /// <returns>The task identity, or no target.</returns>
    internal Guid? ReviewTarget(ProjectViewModel project) => Projects.Selected == project && Selected is { IsProjectKnown: true } thread && FindPlace(thread) == project ? thread.TaskId : null;

    /// <summary>Continues a reviewed task without consuming the unrelated composer.</summary>
    /// <param name="project">The reviewed project.</param>
    /// <param name="task">The captured task.</param>
    /// <param name="prompt">The confirmed request.</param>
    /// <returns>Whether the host accepted the request.</returns>
    internal async Task<bool> SendReviewAsync(ProjectViewModel project, Guid task, string prompt)
    {
        if (IsSending || ReviewTarget(project) != task || Selected is not { } thread)
        {
            return false;
        }

        if (thread.IsActive)
        {
            return await TellAsync(thread, prompt, [], includeAnswers: false);
        }

        var line = _line.Keep(_line.List(project), thread);
        if (line.Length == 0)
        {
            return false;
        }

        return Start(new(Guid.Empty, prompt), line, thread, project) is not null;
    }
}
