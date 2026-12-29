// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Offers optional read-only guidance from a named agent.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Finds the first ready installed orchestrator, or an available local reader.</summary>
    /// <returns>The agent advertised in setup help.</returns>
    internal NodeViewModel? FindSetupReader()
    {
        foreach (var node in Orchestrators)
        {
            if (node.IsReady && !node.Agent.IsHosted && FindHost(node.HostId) is { IsOnline: true })
            {
                return node;
            }
        }

        foreach (var node in FindHost(FindLocalId())?.Nodes ?? [])
        {
            if (node.IsReady && !node.Agent.IsHosted)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>Asks the advertised agent to explain a built-in tip without sending settings or changing permissions.</summary>
    /// <param name="reader">The agent shown when the user opened help.</param>
    /// <param name="tip">A static page description.</param>
    /// <param name="token">Cancelled when the help panel closes.</param>
    /// <returns>Advice for the user.</returns>
    internal async Task<string> ExplainSetupAsync(NodeViewModel reader, string tip, CancellationToken token)
    {
        if (!ReferenceEquals(FindSetupReader(), reader) || FindHost(reader.HostId) is not { IsOnline: true } host)
        {
            return "Agent availability changed. Reopen setup help to choose an available agent.";
        }

        var prompt = "Explain this AgentGrid Master setup tip in three short, safe steps. Use only the tip. "
            + $"Do not invent controls, inspect files, call tools, ask for secrets or change anything. Return plain text. {tip}";
        var answer = await _quick.AskAsync(host.Link, reader.ToReader(string.Empty), prompt, FindLocalId(), token);
        return string.IsNullOrWhiteSpace(answer) ? "No reply. Check the agent connection and try again." : answer.Trim();
    }
}
