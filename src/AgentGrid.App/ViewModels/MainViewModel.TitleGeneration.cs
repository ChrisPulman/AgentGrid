// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes a title suggestion only to the invoking task's orchestrator.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Creates an isolated title request without changing routing or generator defaults.</summary>
    /// <param name="thread">The task whose title is being edited.</param>
    /// <returns>A single-use title session.</returns>
    internal TitleSuggestionViewModel CreateTitleSuggestion(ThreadViewModel thread)
    {
        var source = GenerationDraft.Source(GenerationPurpose.Title, thread, thread.Prompt);
        return new(source, TaskReader(thread));
    }

    /// <summary>Captures a read-only provider route for one task and rejects stale replies.</summary>
    /// <param name="thread">The task to consult.</param>
    /// <returns>A guarded request delegate.</returns>
    private Func<string, CancellationToken, Task<string>> TaskReader(ThreadViewModel thread)
    {
        var taskId = thread.TaskId;
        var hostId = thread.HostId;
        var leader = thread.TitleRoute;
        return async (prompt, token) =>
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

            if (thread.TaskId != taskId || thread.HostId != hostId || thread.TitleRoute != leader
                || leader is null || leader.HostId != hostId || host is not { IsOnline: true } || node is not { IsReady: true })
            {
                throw new InvalidOperationException("This task's orchestrator is unavailable. Reconnect its host and try again.");
            }

            var reader = node.ToReader(string.Empty) with { Model = leader.Model, Effort = leader.Effort };
            var response = await _quick.AskAsync(host.Link, reader, prompt, FindLocalId(), token);
            if (thread.TaskId != taskId || thread.HostId != hostId || thread.TitleRoute != leader)
            {
                throw new InvalidOperationException("The task orchestrator changed.");
            }

            return response;
        };
    }
}
