// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Applies local account selection consistently to tasks and probes.</summary>
internal static class AgentEnvironment
{
    /// <summary>Variables that override the Codex account saved in its home.</summary>
    private static readonly string[] _codexAuthentication = ["OPENAI_API_KEY", "CODEX_API_KEY", "OPENAI_BASE_URL", "OPENAI_ORG_ID", "OPENAI_ORGANIZATION", "OPENAI_PROJECT_ID", "CODEX_AUTH_PATH"];

    /// <summary>Variables that override Claude's saved account or select a different provider.</summary>
    private static readonly string[] _claudeAuthentication =
    [
        "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_OAUTH_TOKEN_FILE_DESCRIPTOR",
        "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "ANTHROPIC_FOUNDRY_API_KEY", "ANTHROPIC_FOUNDRY_BASE_URL", "ANTHROPIC_FOUNDRY_RESOURCE",
    ];

    /// <summary>Applies settings and selects the saved account for a managed local profile.</summary>
    /// <param name="start">The process to configure.</param>
    /// <param name="agent">The selected agent.</param>
    /// <exception cref="InvalidOperationException">The managed account has no absolute home.</exception>
    internal static void Apply(ProcessStartInfo start, AgentSpec agent)
    {
        foreach (var (name, value) in agent.Environment)
        {
            start.Environment[name] = value;
        }

        SelectAccount(start, agent);
    }

    /// <summary>Keeps a managed profile on its saved account after additional credentials are applied.</summary>
    /// <param name="start">The process to configure.</param>
    /// <param name="agent">The selected agent.</param>
    /// <exception cref="InvalidOperationException">The managed account has no absolute home.</exception>
    internal static void SelectAccount(ProcessStartInfo start, AgentSpec agent)
    {
        if (!IsManaged(agent))
        {
            return;
        }

        var variable = AgentProducts.GetHomeVariable(agent.Kind);
        if (!agent.Environment.TryGetValue(variable, out var home) || string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
        {
            throw new InvalidOperationException($"{agent.Name} needs an absolute {variable} for its account profile.");
        }

        var authentication = agent.Kind == AgentKind.Codex ? _codexAuthentication : _claudeAuthentication;
        foreach (var key in new List<string>(start.Environment.Keys))
        {
            if (Array.Exists(authentication, name => name.Equals(key, StringComparison.OrdinalIgnoreCase)))
            {
                _ = start.Environment.Remove(key);
            }
        }

        start.Environment[variable] = home;
    }

    /// <summary>Identifies local provider profiles with dedicated saved accounts.</summary>
    /// <param name="agent">The selected agent.</param>
    /// <returns>Whether dedicated account selection applies.</returns>
    private static bool IsManaged(AgentSpec agent) => agent.IsAccountProfile && agent.Cloud.Length == 0 && agent.Kind is AgentKind.Codex or AgentKind.Claude;
}
