// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;

namespace AgentGrid.Node;

/// <summary>Bridges an explicitly granted local MCP client to a running Master.</summary>
internal static class McpCommand
{
    /// <summary>Reads only the session capability, never an owner credential.</summary>
    /// <param name="args">Command words.</param>
    /// <param name="input">JSON-RPC requests.</param>
    /// <param name="output">JSON-RPC responses.</param>
    /// <returns>The host process status.</returns>
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output)
    {
        var pipe = Environment.GetEnvironmentVariable("AGENTGRID_MCP_PIPE");
        var secret = Environment.GetEnvironmentVariable("AGENTGRID_MCP_TOKEN");
        if (args is not ["mcp"] || string.IsNullOrWhiteSpace(secret) || pipe is null || !Guid.TryParseExact(pipe, "N", out _))
        {
            await Console.Error.WriteLineAsync("Create an MCP client in the running AgentGrid Master and use its session configuration.").ConfigureAwait(false);
            return Program.Failure;
        }

        return await McpProtocol.RunAsync(input, output, (name, json, token) => McpPipeClient.CallAsync(pipe, secret, name, json, token), CancellationToken.None).ConfigureAwait(false);
    }
}
