// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Chooses a ready orchestrator within its configured hours and usage limits.</summary>
/// <param name="orchestrators">The nodes that may lead, in order.</param>
internal sealed class OrchestratorLine(ObservableCollection<NodeViewModel> orchestrators)
{
    /// <summary>Lists the orchestrators for a new task. The ones that are ready come first.</summary>
    /// <param name="project">The project of the task.</param>
    /// <returns>The orchestrators, or none when no one is ready.</returns>
    internal NodeProfile[] List(ProjectViewModel project)
    {
        var ready = new List<NodeProfile>();
        var others = new List<NodeProfile>();
        var closed = new HashSet<Guid>();
        foreach (var node in orchestrators)
        {
            // An orchestrator works in the project folder of its own host.
            if (!project.IsNone && project.Info.FindFolder(node.HostId).Length == 0)
            {
                continue;
            }

            if (!node.IsReady && !node.IsUsedUp && !node.IsOutsideHours)
            {
                // An offline or otherwise unavailable host blocks its other agents too.
                _ = closed.Add(node.HostId);
            }

            (node.IsReady && !closed.Contains(node.HostId) ? ready : others).Add(node.ToProfile());
        }

        return ready.Count == 0 ? [] : [.. ready, .. others];
    }

    /// <summary>Keeps the previous leader while it remains ready.</summary>
    /// <param name="line">The orchestrators for a new task.</param>
    /// <param name="thread">The conversation, or <see langword="null"/> for a new one.</param>
    /// <returns>The orchestrators for this conversation.</returns>
    internal NodeProfile[] Keep(NodeProfile[] line, ThreadViewModel? thread)
    {
        if (line.Length == 0 || thread is null || FindLeader(thread) is not { } last || last.HostId != line[0].HostId || FindNode(last) is not { IsReady: true })
        {
            return line;
        }

        var leader = Array.Find(line, node => node.IsSameNode(last));
        return leader is null ? line : [leader, .. Array.FindAll(line, node => node != leader)];
    }

    /// <summary>Says why no orchestrator can begin.</summary>
    /// <param name="project">The project of the task.</param>
    /// <returns>The reason.</returns>
    internal string DescribeAbsence(ProjectViewModel project)
    {
        foreach (var node in orchestrators)
        {
            if ((!project.IsNone && project.Info.FindFolder(node.HostId).Length == 0) || node.IsReady || node.IsUsedUp)
            {
                continue;
            }

            var reason = node.IsOutsideHours ? node.AvailabilityDescription : node.Summary;
            return $"No orchestrator is ready. {node.Name} on {node.HostName}: {reason}.";
        }

        return project.IsNone
            ? "No orchestrator is ready. Choose one in Settings, Orchestrators."
            : $"No orchestrator that has {project.Name} is ready. Clone the project to its computer in the Project tab.";
    }

    /// <summary>Checks whether an orchestrator led a conversation last, so that it knows what was said.</summary>
    /// <param name="node">The orchestrator.</param>
    /// <param name="thread">The conversation, or <see langword="null"/> for a new one.</param>
    /// <param name="explicitAccount">Require a recorded installation instead of inferring it from display names.</param>
    /// <returns>Whether it did.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool HasLed(NodeProfile node, ThreadViewModel? thread, bool explicitAccount = false) =>
        thread is not null && (explicitAccount ? thread.Leader : FindLeader(thread))?.IsSameNode(node) == true;

    /// <summary>Finds an orchestrator in the list.</summary>
    /// <param name="profile">What a task knows about it.</param>
    /// <returns>The orchestrator, or <see langword="null"/> when it does not lead any more.</returns>
    internal NodeViewModel? FindNode(NodeProfile profile)
    {
        foreach (var node in orchestrators)
        {
            if (node.HostId == profile.HostId && node.InstallationId == profile.InstallationId)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Finds the orchestrator that led a conversation last. After a change, only its name is known.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The orchestrator, or <see langword="null"/> when that is not certain.</returns>
    private NodeProfile? FindLeader(ThreadViewModel thread)
    {
        if (thread.Leader is { } known)
        {
            return known;
        }

        NodeProfile? leader = null;
        foreach (var node in orchestrators)
        {
            if (node.HostId != thread.HostId || node.FullName != thread.Main.Node)
            {
                continue;
            }

            if (leader is not null)
            {
                return null;
            }

            leader = node.ToProfile();
        }

        return leader;
    }
}
