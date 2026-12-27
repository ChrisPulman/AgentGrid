// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Does what the user chooses in the list of tasks.</summary>
internal interface ITaskOwner
{
    /// <summary>Shows a task and opens its project.</summary>
    /// <param name="thread">The task.</param>
    void Open(ThreadViewModel thread);

    /// <summary>Remembers the name that the user gave to a task.</summary>
    /// <param name="thread">The task.</param>
    void SaveTitle(ThreadViewModel thread);

    /// <summary>Says why a task cannot be deleted now.</summary>
    /// <param name="thread">The task.</param>
    /// <returns>The reason in a few words, or an empty string when it can be deleted.</returns>
    string DescribeDuty(ThreadViewModel thread);

    /// <summary>Deletes a task after a question.</summary>
    /// <param name="thread">The task.</param>
    void Delete(ThreadViewModel thread);

    /// <summary>Removes a project with its tasks after a question.</summary>
    /// <param name="project">The project.</param>
    void Remove(ProjectInfo project);
}
