// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;

namespace AgentGrid.Core.Client;

/// <summary>Connects one local tool request to the consenting Master.</summary>
internal static class McpPipeClient
{
    /// <summary>Performs one bounded exchange without retrying accepted operations.</summary>
    /// <param name="name">Master endpoint.</param>
    /// <param name="clientToken">Client credential.</param>
    /// <param name="toolName">Allowed tool name.</param>
    /// <param name="argumentsJson">Tool arguments.</param>
    /// <param name="token">Caller cancellation.</param>
    /// <returns>The response JSON.</returns>
    /// <exception cref="InvalidOperationException">The Master refused the operation.</exception>
    /// <exception cref="IOException">The exchange could not be confirmed.</exception>
    internal static async Task<string> CallAsync(string name, string clientToken, string toolName, string argumentsJson, CancellationToken token)
    {
        McpPipeFrame.RequireName(name);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(McpPipeFrame.Deadline);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(pipe, clientToken, McpPipeFrame.MaximumToken, deadline.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(pipe, toolName, McpPipeFrame.MaximumTool, deadline.Token).ConfigureAwait(false);
            await McpPipeFrame.WriteAsync(pipe, argumentsJson, McpPipeFrame.MaximumBytes, deadline.Token).ConfigureAwait(false);
            await pipe.FlushAsync(deadline.Token).ConfigureAwait(false);
            var state = new byte[1];
            await pipe.ReadExactlyAsync(state, deadline.Token).ConfigureAwait(false);
            if (state[0] == 0)
            {
                throw new InvalidOperationException("The Master refused this MCP request.");
            }

            if (state[0] != 1)
            {
                throw new IOException("Invalid MCP response.");
            }

            return await McpPipeFrame.ReadAsync(pipe, McpPipeFrame.MaximumBytes, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("The MCP exchange timed out. Check the Master before retrying.");
        }
        catch (Exception error) when (McpPipeFrame.IsTransport(error))
        {
            throw new IOException("The MCP exchange could not be confirmed. Check the Master before retrying.");
        }
    }
}
