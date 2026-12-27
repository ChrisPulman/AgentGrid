// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Lists the agent products AgentGrid can run.</summary>
internal static class AgentProducts
{
    /// <summary>The argument with which several products serve the protocol.</summary>
    private const string ServeArgument = "acp";

    /// <summary>The variable with settings for one process of OpenCode. Without it, OpenCode does not ask before it acts.</summary>
    private const string OpenCodeSettings = "OPENCODE_CONFIG_CONTENT";

    /// <summary>The products that speak the Agent Client Protocol.</summary>
    private static readonly ImmutableArray<AgentProduct> _products =
    [
        new(AgentKind.Copilot, "copilot", ["--acp"], "copilot login")
        {
            HomeVariable = "COPILOT_HOME",
            Home = ".copilot",
            ServersFile = "mcp-config.json",
            Environment = [("COPILOT_AUTO_UPDATE", "false")],
        },
        new(AgentKind.Grok, "grok", ["--no-auto-update", "agent", "stdio"], "grok login") { HomeVariable = "GROK_HOME", SignInMethods = ["cached_token", "xai.api_key"] },
        new(AgentKind.OpenCode, "opencode", [ServeArgument], "opencode auth login")
        {
            HomeVariable = "XDG_DATA_HOME",
            Environment = [(OpenCodeSettings, """{"permission":{"edit":"ask","bash":"ask"}}""")],
        },
        new(AgentKind.Antigravity, "agy", [ServeArgument], "agy acp --login")
        {
            HomeVariable = "GEMINI_HOME",
            HomeArgument = "--gemini-dir",
            SignInMethods = ["oauth-personal", "gemini-api-key"],
            Environment = [("AGY_CLI_DISABLE_AUTO_UPDATE", "true")],
        },
        new(AgentKind.Muse, "muse", [ServeArgument], "muse, then /login") { HomeVariable = "XDG_CONFIG_HOME", Environment = [("MUSE_EXPERIMENTAL_ACP", "on"), ("MUSE_NO_AUTO_UPDATE", "1")] },
        new(AgentKind.Fx, "fx", [ServeArgument, "--permission-mode", "ask"], "fx login") { HomeVariable = "FX_HOME", Environment = [("FX_AUTO_UPGRADE", "0")] },
        new(AgentKind.Kiro, "kiro-cli", [ServeArgument, "--agent-engine=v3", "--auth-method=cli"], "kiro-cli login")
        {
            HomeVariable = "KIRO_HOME",
            Home = ".kiro",
            ServersFile = "settings/mcp.json",
            Environment = [("KIRO_NO_AUTO_UPDATE", "1")],
        },
        new(AgentKind.Other, string.Empty, [], "the sign-in command of the agent"),
    ];

    /// <summary>Gets the products that can be added by name.</summary>
    public static ImmutableArray<AgentKind> Kinds { get; } =
    [
        AgentKind.Claude, AgentKind.Codex, AgentKind.Copilot, AgentKind.Grok, AgentKind.OpenCode, AgentKind.Antigravity,
        AgentKind.Muse, AgentKind.Pi, AgentKind.Fx, AgentKind.Kiro, AgentKind.Other,
    ];

    /// <summary>Creates a driver for each product.</summary>
    /// <returns>The drivers.</returns>
    internal static IAgentDriver[] CreateDrivers()
    {
        var drivers = new List<IAgentDriver>(Kinds.Length) { new ClaudeDriver(), new CodexDriver(), new PiDriver(), new CodexCloudDriver(), new CopilotCloudDriver() };
        foreach (var product in _products)
        {
            drivers.Add(new AcpDriver(product));
        }

        return [.. drivers];
    }

    /// <summary>Finds the variable that gives an account of a product its own settings folder.</summary>
    /// <param name="kind">The product.</param>
    /// <returns>The variable, or an empty string when there is none.</returns>
    internal static string GetHomeVariable(AgentKind kind) => kind switch
    {
        AgentKind.Claude => "CLAUDE_CONFIG_DIR",
        AgentKind.Codex => "CODEX_HOME",
        AgentKind.Pi => "PI_CODING_AGENT_DIR",
        _ => Find(kind).HomeVariable,
    };

    /// <summary>Finds how to use a product that speaks the Agent Client Protocol.</summary>
    /// <param name="kind">The product.</param>
    /// <returns>Its description. Every unknown product gets the one without special needs.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static AgentProduct Find(AgentKind kind)
    {
        foreach (var product in _products)
        {
            if (product.Kind == kind)
            {
                return product;
            }
        }

        return _products[^1];
    }
}
