// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Stores the local project list and its presentation preferences.</summary>
internal sealed partial class MainViewModel
{
    /// <inheritdoc/>
    public void SaveProjects(ProjectInfo[] projects, Guid selected)
    {
        Change(known => known with
        {
            Projects = projects,
            ProjectId = selected,
            HiddenSubagentProjects = Array.FindAll(known.HiddenSubagentProjects, id => Array.Exists(projects, project => project.Id == id)),
        });
        _services?.Refresh();
        Tasks.Arrange();
        ShowTeam();
        ShareSchedule();
    }

    /// <summary>Checks the display preference on this Master without changing the agent's permissions.</summary>
    /// <param name="project">The local project.</param>
    /// <returns>Whether native subagent activity is visible.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool ShowsSubagents(Guid project) => !Array.Exists(_settings.HiddenSubagentProjects, id => id == project);
}
