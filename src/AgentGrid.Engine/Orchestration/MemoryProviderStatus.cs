// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Summarizes the selected providers on the authenticated Master and CLI route.</summary>
internal static class MemoryProviderStatus
{
    /// <summary>Reports the same task scope, current catalog and negotiated transports to both clients.</summary>
    /// <param name="owner">Owner name.</param>
    /// <param name="state">Authorized task.</param>
    /// <param name="hosts">Current peer catalog.</param>
    /// <param name="response">Memory server status.</param>
    /// <returns>Readable status with one line per configured route.</returns>
    internal static string Describe(string owner, TaskState state, PeerHosts hosts, string response)
    {
        var task = state.Request;
        var result = new StringBuilder();
        _ = result.AppendLine($"Owner {owner} · generation {state.MemoryGeneration} · cloud export {(task.AllowCloudMemory ? "allowed" : "off")}");
        _ = result.AppendLine($"conversation {state.MemoryId:N}");
        _ = result.AppendLine(response);
        _ = result.Append($"Orchestrator · {Route(state.Leader)}");
        for (var index = 0; index < task.Workers.Length; index++)
        {
            _ = result.AppendLine().Append($"Worker {index + 1} · {Route(task.Workers[index])}");
        }

        return result.ToString();

        string Route(NodeProfile profile)
        {
            var host = hosts.Find(profile.HostId);
            var last = state.MemoryModes.Find(profile);
            if (last is not null && (state.IsFinished || host is not { IsOnline: true }))
            {
                var label = state.IsFinished ? "last used" : "offline · reconnect and refresh";
                return $"{last.Kind} · {Mode(last.Kind, last.Hosted, task.AllowCloudMemory, last.Native)} · {profile.Name} · {label}";
            }

            if (host is not { IsOnline: true })
            {
                return state.IsFinished ? "No recorded route" : "Offline · reconnect the node and refresh";
            }

            return Connected(host, profile, last);
        }

        string Connected(PeerHost host, NodeProfile profile, MemoryRoute? last)
        {
            var agent = host.FindAgent(profile.InstallationId);
            if (agent is null || !agent.IsUsable)
            {
                return host.IsChecking(profile.InstallationId) ? "Checking provider · refresh shortly" : "Unavailable · check the node’s provider setup";
            }

            var access = profile.Permission == PermissionLevel.ReadOnly ? "read only" : "read and write";
            var mode = Mode(agent.Kind, agent.IsHosted, task.AllowCloudMemory, last?.Native);
            return $"{agent.Kind} · {mode} · {host.Member.Name}" + (agent.IsHosted && !task.AllowCloudMemory ? string.Empty : $" · {access}");
        }
    }

    /// <summary>Distinguishes configured support from the actual ACP negotiation.</summary>
    /// <param name="kind">Provider kind.</param>
    /// <param name="hosted">Whether the job runs in the cloud.</param>
    /// <param name="export">Task export consent.</param>
    /// <param name="native">Most recent ACP negotiation.</param>
    /// <returns>Selected route.</returns>
    internal static string Mode(AgentKind kind, bool hosted, bool export, bool? native)
    {
        if (hosted)
        {
            return export ? "cloud mediation" : "cloud export disabled";
        }

        return kind switch
        {
            AgentKind.Claude or AgentKind.Codex => "MCP + mediation",
            AgentKind.Pi => "mediation",
            _ when native is true => "ACP · HTTP MCP + mediation",
            _ when native is false => "ACP · mediation only",
            _ => "ACP · mediation available, HTTP MCP unconfirmed",
        };
    }
}
