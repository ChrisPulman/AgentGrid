// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Gives projects access to the hosts and the settings.</summary>
internal interface IProjectOwner
{
    /// <summary>Gets the hosts.</summary>
    ObservableCollection<HostViewModel> Hosts { get; }

    /// <summary>Finds a host.</summary>
    /// <param name="hostId">The host.</param>
    /// <returns>The host, or <see langword="null"/> when it was removed.</returns>
    HostViewModel? FindHost(Guid hostId);

    /// <summary>Keeps the projects.</summary>
    /// <param name="projects">The projects.</param>
    /// <param name="selected">The one that is open.</param>
    void SaveProjects(ProjectInfo[] projects, Guid selected);

    /// <summary>Gives the grid a task in the open project.</summary>
    /// <param name="prompt">The task.</param>
    void Ask(string prompt);

    /// <summary>Asks an agent of a host for a short text. The agent can only read.</summary>
    /// <param name="hostId">The host.</param>
    /// <param name="folder">The folder to work in.</param>
    /// <param name="prompt">The question.</param>
    /// <returns>The answer, or an empty string when no agent is ready or has one.</returns>
    Task<string> AskAgentAsync(Guid hostId, string folder, string prompt);
}
