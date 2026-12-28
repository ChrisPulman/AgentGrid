// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;

namespace AgentGrid.Node;

/// <summary>Exposes explicit local consent and authenticated persistent terminal operations.</summary>
internal static class TerminalCommand
{
    /// <summary>Runs a terminal command without accepting provider task credentials.</summary>
    /// <param name="args">The operation and option pairs.</param>
    /// <param name="input">The raw stdin source.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="nodeFolder">The local owner store, or null for the installed node.</param>
    /// <returns>The stable exit code.</returns>
    internal static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, string? nodeFolder = null)
    {
        try
        {
            var options = TerminalOptions.Parse(args);
            if (options.Action is TerminalOptions.Allow or TerminalOptions.Revoke)
            {
                TerminalConsent.Set(nodeFolder ?? AgentGridPaths.Node, options.Request.Folder, options.MasterName, options.Action == TerminalOptions.Allow);
                await WriteAsync(output, new() { Output = "Terminal project authorization updated for the selected Master." }, CancellationToken.None).ConfigureAwait(false);
                return 0;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            var endpoint = await TerminalConnection.LoadAsync(options, timeout.Token).ConfigureAwait(false);
            return await RunAsync(endpoint, options, input, output, timeout.Token).ConfigureAwait(false);
        }
        catch (ArgumentException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "Check terminal options. Remote operations require a dedicated AGENTGRID_TERMINAL_CONFIG or explicit --local true.").ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return await ErrorAsync(output, TaskExit.Usage, "The dedicated terminal Master profile is not valid JSON.").ConfigureAwait(false);
        }
        catch (AuthenticationException)
        {
            return await ErrorAsync(output, TaskExit.Authentication, "The node certificate or terminal Master profile was rejected.").ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return await ErrorAsync(output, Program.Failure, "The host refused the terminal request. Check the local project grant for this Master.").ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException
            or System.Net.Sockets.SocketException or InvalidDataException)
        {
            return await ErrorAsync(
                output,
                TaskExit.Transport,
                "The terminal operation was not confirmed. Check the connection and retry with the same session ID and input sequence.").ConfigureAwait(false);
        }
    }

    /// <summary>Executes a terminal operation with an explicit paired Master endpoint.</summary>
    /// <param name="endpoint">The selected terminal Master endpoint.</param>
    /// <param name="options">The validated request.</param>
    /// <param name="input">The raw stdin source.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops input, connection or polling.</param>
    /// <returns>Zero on success or one when the host denies the operation.</returns>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, TerminalOptions options, TextReader input, TextWriter output, CancellationToken cancellationToken)
    {
        await using var link = new NodeLink(endpoint, new TaskObservation(Guid.Empty, null), TimeProvider.System);
        await TerminalConnection.ReadyAsync(link, cancellationToken).ConfigureAwait(false);
        var reply = await TerminalExchange.RunAsync(options, input, (request, token) => HostCalls.TerminalAsync(link, request, token), cancellationToken).ConfigureAwait(false);
        await WriteAsync(output, reply, cancellationToken).ConfigureAwait(false);
        return reply.Error.Length == 0 ? 0 : Program.Failure;
    }

    /// <summary>Writes one bounded terminal response as JSON.</summary>
    /// <param name="output">The destination.</param>
    /// <param name="reply">The host reply.</param>
    /// <param name="cancellationToken">Stops output.</param>
    /// <returns>The write.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task WriteAsync(TextWriter output, TerminalReply reply, CancellationToken cancellationToken) =>
        output.WriteLineAsync(JsonSerializer.Serialize(reply, TerminalJsonContext.Default.TerminalReply).AsMemory(), cancellationToken);

    /// <summary>Writes a sanitized terminal error without reflecting credential values.</summary>
    /// <param name="output">The destination.</param>
    /// <param name="code">The exit code.</param>
    /// <param name="error">The recovery message.</param>
    /// <returns>The supplied exit code.</returns>
    private static async Task<int> ErrorAsync(TextWriter output, int code, string error)
    {
        await WriteAsync(output, new() { Error = error }, CancellationToken.None).ConfigureAwait(false);
        return code;
    }
}
