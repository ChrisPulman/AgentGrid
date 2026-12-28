// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Opens the selected computer's exact local Git checkout for advanced review.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates an isolated review for the currently selected project and location.</summary>
    /// <param name="project">The project shown in the side panel.</param>
    /// <returns>The local Git review.</returns>
    /// <exception cref="IOException">A different project or remote location is selected.</exception>
    internal GitReviewManager ReviewGit(ProjectViewModel project)
    {
        var id = FindLocalId();
        if (project != Projects.Selected || project.Place is not { } place || place.HostId != id || FindHost(id) is not { IsOnline: true } host)
        {
            throw new IOException("Select the local project folder and connect this computer before reviewing Git history.");
        }

        return new(this, project, place, host);
    }
}
