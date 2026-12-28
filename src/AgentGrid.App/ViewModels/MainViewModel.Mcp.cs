// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Services.Mcp;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes external client work through the original Master connection.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Session authority created only when its window is opened.</summary>
    private McpAccess? _access;

    /// <summary>Gets the local consent authority.</summary>
    internal McpAccess Access => _access ??= new(this, _store.Folder, TimeProvider.System);

    /// <summary>Identifies the eligible selection without reading the draft.</summary>
    /// <returns>The selected project and first ready orchestrator.</returns>
    internal (ProjectInfo Project, NodeProfile Leader)? McpTarget()
    {
        var place = Projects.Selected;
        return place.IsNone || _line.List(place) is not [var leader, ..] || !MatchesWorkflowProject(place.Info, leader.HostId) ? null : (place.Info, leader);
    }

    /// <summary>Finds a conversation that could be explicitly shared for observation.</summary>
    /// <returns>The selected project task.</returns>
    internal ThreadViewModel? McpSelected() =>
        McpTarget() is { } target && Selected is { } thread && thread.Project?.Id == target.Project.Id && thread.HostId == target.Leader.HostId ? thread : null;

    /// <summary>Checks that the original configuration remains current.</summary>
    /// <param name="grant">Pinned scope.</param>
    /// <returns>Whether the host and project are still available.</returns>
    internal bool McpCurrent(McpGrant grant) =>
        MatchesWorkflowProject(grant.Project, grant.Leader.HostId) && FindHost(grant.Leader.HostId) is { IsOnline: true }
        && _line.FindNode(grant.Leader) is { IsReady: true } node && node.ToProfile() == grant.Leader;

    /// <summary>Checks the current turn and original host before returning a thread.</summary>
    /// <param name="grant">Approved scope.</param>
    /// <param name="id">Exact turn.</param>
    /// <returns>The matching thread.</returns>
    /// <exception cref="InvalidOperationException">The turn is no longer in scope.</exception>
    internal ThreadViewModel McpThread(McpGrant grant, Guid id) =>
        _threads.TryGetValue(id, out var thread) && thread.TaskId == id && thread.HostId == grant.Leader.HostId && thread.Project?.Id == grant.Project.Id
            ? thread
            : throw new InvalidOperationException("Task unavailable.");

    /// <summary>Uses the node's explicitly supported external task operation.</summary>
    /// <param name="grant">Approved scope.</param>
    /// <param name="id">Master-issued identity.</param>
    /// <param name="prompt">Client text.</param>
    /// <param name="token">Request deadline.</param>
    /// <returns>The start acknowledgement.</returns>
    /// <exception cref="InvalidOperationException">The selected host is unavailable.</exception>
    internal async Task StartMcpAsync(McpGrant grant, Guid id, string prompt, CancellationToken token)
    {
        var hostId = grant.Leader.HostId;
        var host = FindHost(hostId) ?? throw new InvalidOperationException("Disconnected.");
        var folder = grant.Project.FindFolder(hostId);
        var leader = grant.Leader with { Permission = PermissionLevel.ReadOnly, IsUltracode = false, WorkingDirectory = folder, Instructions = string.Empty };
        var project = new ProjectInfo(grant.Project.Id, grant.Project.Name, string.Empty, [new(hostId, folder)]);
        var request = new TaskRequest(id, prompt, [leader], [], string.Empty, string.Empty) { ExternalClient = grant.Info.Id, Project = project };
        var body = JsonSerializer.SerializeToUtf8Bytes(request, ControlJsonContext.Default.TaskRequest);
        _ = await host.Link.CallAsync(HostCall.StartExternal, body, static (buffer, bytes) => buffer.WriteRaw(bytes), token);
        if (!_threads.TryGetValue(id, out var thread))
        {
            var summary = new RunSummary(id, true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, Leader = $"{leader.Name} on {host.Name}" };
            thread = Follow(summary, hostId, null);
        }

        thread.Leader = leader;
        SaveConversations();
    }

    /// <summary>Steers without forwarding draft answers or attachments.</summary>
    /// <param name="thread">Approved active turn.</param>
    /// <param name="prompt">Message only.</param>
    /// <returns>The confirmed receipt.</returns>
    internal async Task<bool> MessageMcpAsync(ThreadViewModel thread, string prompt) =>
        !IsSending && thread.IsActive && thread.Approvals.Count == 0 && await TellAsync(thread, prompt, [], includeAnswers: false);
}
