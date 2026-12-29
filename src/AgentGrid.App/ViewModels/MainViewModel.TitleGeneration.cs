// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes a title suggestion only to the invoking task's orchestrator.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates an isolated title request without changing routing or generator defaults.</summary>
    /// <param name="thread">The task whose title is being edited.</param>
    /// <returns>A single-use title session.</returns>
    internal TitleSuggestionViewModel CreateTitleSuggestion(ThreadViewModel thread)
    {
        var taskId = thread.TaskId;
        var hostId = thread.HostId;
        var leader = thread.Leader;
        var source = GenerationDraft.Source(GenerationPurpose.Title, thread, thread.Prompt);
        return new(source, async (prompt, token) =>
        {
            var host = FindHost(hostId);
            NodeViewModel? node = null;
            if (host is not null)
            {
                foreach (var candidate in host.Nodes)
                {
                    if (candidate.InstallationId != leader?.InstallationId)
                    {
                        continue;
                    }

                    node = candidate;
                    break;
                }
            }

            if (thread.TaskId != taskId || thread.HostId != hostId || thread.Leader != leader
                || leader is null || leader.HostId != hostId || host is not { IsOnline: true } || node is not { IsReady: true })
            {
                throw new InvalidOperationException("This task's orchestrator is unavailable. Reconnect its host and try again.");
            }

            var reader = leader with { Permission = PermissionLevel.ReadOnly, Instructions = string.Empty, IsUltracode = false };
            return await _quick.AskAsync(host.Link, reader, prompt, FindLocalId(), token);
        });
    }
}
