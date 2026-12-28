// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Memory;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Owns the project-specific routes for one provider process.</summary>
/// <param name="node">Host profile.</param>
/// <param name="owner">Authenticated submitting peer.</param>
/// <param name="activity">Optional run activity receiver.</param>
internal sealed class SharedToolTurn(string node, string? owner, Action<RunActivity>? activity = null) : IAsyncDisposable
{
    /// <summary>Capture budget shared by every server in this turn.</summary>
    private readonly SharedEndpoint.ReplyBudget _replyBudget = new();

    /// <summary>Local endpoints disposed when the provider exits.</summary>
    private readonly List<MemoryBridge> _routes = [];

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        foreach (var route in _routes)
        {
            await route.DisposeAsync().ConfigureAwait(false);
        }

        _routes.Clear();
    }

    /// <summary>Applies reviewed instructions and local URLs without editing provider files.</summary>
    /// <param name="request">Prepared local request.</param>
    /// <param name="agent">Current provider inventory.</param>
    /// <param name="cloud">Whether this is an external job.</param>
    /// <returns>Per-turn overrides.</returns>
    /// <exception cref="InvalidOperationException">A provider registration already owns a requested name.</exception>
    internal RunRequest Prepare(RunRequest request, AgentInstallation? agent, bool cloud)
    {
        var project = Scope(request);
        if (owner is null || project == Guid.Empty || agent is null || cloud || !SharedToolManager.Consent.Allows(node, owner))
        {
            return request;
        }

        var store = new SharedToolStore(node);
        var servers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var instructions = new StringBuilder(request.Instructions);
        foreach (var item in store.List(project, owner))
        {
            if (!SharedCompatibility.Supports(agent, item))
            {
                continue;
            }

            if (SharedCompatibility.Conflict(agent, item.Name))
            {
                throw new InvalidOperationException($"Project tool {item.Name} conflicts with a provider setting. Resolve the collision in Skills and MCP.");
            }

            if (item.Url.Length == 0)
            {
                _ = instructions.AppendLine().Append("Project skill · ").AppendLine(item.Name).AppendLine(item.Skill);
                continue;
            }

            var bridge = SharedEndpoint.Start(
                item.Url,
                SharedToolManager.Resolve(item),
                item.Tools,
                () => SharedToolManager.Consent.Allows(node, owner) && store.Active(project, owner, item.Name, item.Revision),
                reply => activity?.Invoke(new RunActivity("Tool reply", item.Name) { Reply = reply with { Server = item.Name } }),
                _replyBudget);
            _routes.Add(bridge);
            servers.Add(item.Name, bridge.Endpoint);
        }

        return request with { Instructions = instructions.ToString(), SharedServers = servers };
    }

    /// <summary>Uses the actual checkout when present, otherwise the selected project.</summary>
    /// <param name="request">The incoming turn.</param>
    /// <returns>The project identifier.</returns>
    private static Guid Scope(RunRequest request) => request.ProjectId == Guid.Empty ? request.ToolProjectId : request.ProjectId;
}
