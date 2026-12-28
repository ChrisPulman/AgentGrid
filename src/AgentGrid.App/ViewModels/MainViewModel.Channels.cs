// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Connectors;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Starts an explicitly reviewed read-only task independently of the composer.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Opens the private thread index for this profile.</summary>
    /// <returns>The channel ledger.</returns>
    internal ChannelLedger OpenChannelLedger() => new(_store.Folder);

    /// <summary>Submits a durable conversation link without inheriting attachments, workers or a prior session.</summary>
    /// <param name="task">Reserved task identifier.</param>
    /// <param name="prompt">Reviewed request.</param>
    /// <param name="project">Selected checkout.</param>
    /// <param name="profile">Approved read-only provider.</param>
    /// <returns>The tracked conversation.</returns>
    /// <exception cref="InvalidOperationException">The computer disconnected.</exception>
    internal ThreadViewModel StartChannelTask(Guid task, string prompt, ProjectInfo project, NodeProfile profile)
    {
        var request = new TaskRequest(task, prompt, [profile], [], string.Empty, string.Empty) { Project = project, MasterHostId = FindLocalId() };
        if (FindHost(profile.HostId) is not { IsOnline: true } host || !host.Link.StartTask(request))
        {
            throw new InvalidOperationException("The computer disconnected. Check the task list before retrying.");
        }

        var summary = new RunSummary(task, true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, Leader = $"{profile.Name} on {host.Name}" };
        var thread = Follow(summary, profile.HostId, null);
        thread.Leader = profile;
        SaveConversations();
        return thread;
    }
}
