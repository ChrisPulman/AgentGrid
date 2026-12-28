// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Applies the same compatibility rules in the Master and on the launch host.</summary>
internal static class SharedCompatibility
{
    /// <summary>Describes native and project-specific tools, with collisions and restrictions.</summary>
    /// <param name="agent">Discovered provider.</param>
    /// <param name="items">Host registrations.</param>
    /// <returns>The effective provider inventory.</returns>
    internal static string Describe(AgentInstallation agent, SharedTool[] items)
    {
        var summary = new StringBuilder(agent.Name);
        _ = summary.Append(agent.IsHosted ? " · hosted" : $" · {agent.Kind}");
        foreach (var name in agent.Servers)
        {
            _ = summary.AppendLine().Append("Native MCP · ").Append(name);
        }

        foreach (var skill in agent.Skills)
        {
            _ = summary.AppendLine().Append("Native skill · ").Append(skill.Name);
        }

        foreach (var item in items)
        {
            _ = summary.AppendLine().Append(item.Name).Append(" · ");
            if (Conflict(agent, item.Name))
            {
                _ = summary.Append("Name collision with provider settings");
            }
            else if (!Supports(agent, item))
            {
                _ = summary.Append("Unavailable on this provider");
            }
            else if (item.Url.Length == 0)
            {
                _ = summary.Append("Project instructions");
            }
            else
            {
                var adapter = agent.Kind is AgentKind.Codex or AgentKind.Claude ? "HTTP MCP" : "Requires ACP HTTP support";
                _ = summary.Append(adapter).Append(" · ").AppendJoin(", ", item.Tools);
            }
        }

        return summary.ToString();
    }

    /// <summary>Whether the provider can receive this capability without exporting it.</summary>
    /// <param name="agent">Installed provider.</param>
    /// <param name="item">Approved registration.</param>
    /// <returns>Whether this route is supported.</returns>
    internal static bool Supports(AgentInstallation agent, SharedTool item) =>
        !agent.IsHosted && agent.Kind != AgentKind.None && (item.Url.Length == 0 || agent.Kind != AgentKind.Pi);

    /// <summary>Detects a provider-owned name before modifying launch arguments.</summary>
    /// <param name="agent">Current provider.</param>
    /// <param name="name">Registration name.</param>
    /// <returns>Whether the name is taken.</returns>
    internal static bool Conflict(AgentInstallation agent, string name)
    {
        foreach (var server in agent.Servers)
        {
            if (string.Equals(server, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var skill in agent.Skills)
        {
            if (string.Equals(skill.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
