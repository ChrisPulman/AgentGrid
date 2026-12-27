// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>A process-local bridge credential that is never inherited by child processes or persisted.</summary>
/// <param name="Token">The user's secret.</param>
/// <param name="Port">The loopback port.</param>
internal sealed record EditorBridgeSettings(string Token, int Port)
{
    /// <summary>The token environment variable consumed at the first desktop entry point.</summary>
    internal const string TokenVariable = "AGENTGRID_EDITOR_TOKEN";

    /// <summary>The corresponding local port variable.</summary>
    internal const string PortVariable = "AGENTGRID_EDITOR_PORT";

    /// <summary>Consumes configuration before startup can spawn a node, watcher, agent or Git process.</summary>
    /// <returns>The explicit settings, or no enabled bridge.</returns>
    internal static EditorBridgeSettings? TakeEnvironment()
    {
        var token = Environment.GetEnvironmentVariable(TokenVariable);
        var port = Environment.GetEnvironmentVariable(PortVariable);
        Environment.SetEnvironmentVariable(TokenVariable, null);
        Environment.SetEnvironmentVariable(PortVariable, null);
        return token is { Length: >= EditorBridge.MinimumToken }
            ? new(token, int.TryParse(port, out var configured) ? configured : EditorBridge.DefaultPort)
            : null;
    }
}
