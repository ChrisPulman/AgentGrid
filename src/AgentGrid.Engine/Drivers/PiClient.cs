// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Talks to Pi, which has a protocol of its own. It makes one call at a time and handles the reports in between.</summary>
/// <param name="process">The agent.</param>
/// <param name="sink">Receives the output, or null when nobody needs it.</param>
internal sealed class PiClient(AgentProcess process, IRunSink? sink)
{
    /// <summary>The number of the last call.</summary>
    private int _call;

    /// <summary>The problem of the last answer of the model, or an empty string.</summary>
    private string _problem = string.Empty;

    /// <summary>Gets the answer to the last call.</summary>
    public JsonCursor Data => new JsonCursor(process.Line.Span)["data"u8];

    /// <summary>Makes a call without parameters.</summary>
    /// <param name="command">The call.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or an empty string when the call worked.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<string> CallAsync(string command, CancellationToken cancellationToken) => CallAsync(command, 0, static (_, _) => { }, cancellationToken);

    /// <summary>Makes a call and waits for the answer.</summary>
    /// <typeparam name="TState">What the call is made of.</typeparam>
    /// <param name="command">The call.</param>
    /// <param name="state">The parts of the call.</param>
    /// <param name="write">Writes the parameters.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or an empty string when the call worked.</returns>
    /// <exception cref="IOException">Pi has stopped.</exception>
    internal async Task<string> CallAsync<TState>(string command, TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        _call++;
        var call = $"{_call}";
        await process.WriteAsync(
            (call, command, state, write),
            static (writer, message) =>
            {
                writer.WriteString(JsonNames.Id, message.call);
                writer.WriteString(JsonNames.Type, message.command);
                message.write(writer, message.state);
            },
            cancellationToken).ConfigureAwait(false);
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!IsMessage())
            {
                continue;
            }

            var root = new JsonCursor(process.Line.Span);
            if (root[JsonNames.Type].Is(JsonNames.Response) && root[JsonNames.Id].GetString() == call)
            {
                var error = root[JsonNames.Error].GetString();
                return root["success"u8].Token == JsonTokenType.False ? $"Pi refused the call {command}. {error}" : string.Empty;
            }

            _ = Handle(root, cancellationToken);
        }

        throw new IOException(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Handles the reports until Pi has nothing left to do.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The problem, or an empty string when the task is done.</returns>
    /// <exception cref="IOException">Pi has stopped.</exception>
    internal async Task<string> FinishAsync(CancellationToken cancellationToken)
    {
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            if (IsMessage() && Handle(new(process.Line.Span), cancellationToken))
            {
                return _problem;
            }
        }

        throw new IOException(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Streams a piece of the answer.</summary>
    /// <param name="change">The piece.</param>
    /// <param name="output">Receives it.</param>
    private static void Stream(JsonCursor change, IRunSink output)
    {
        if (change[JsonNames.Type].Is("text_delta"u8))
        {
            change["delta"u8].Stream(output, OutputChannel.Answer);
        }
        else if (change[JsonNames.Type].Is("thinking_delta"u8))
        {
            change["delta"u8].Stream(output, OutputChannel.Reasoning);
        }
    }

    /// <summary>Checks whether the current line is a message and not a note for people.</summary>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsMessage() => process.Line.Span.StartsWith("{"u8);

    /// <summary>Handles a report.</summary>
    /// <param name="root">The report.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    /// <returns>Whether Pi has nothing left to do.</returns>
    private bool Handle(JsonCursor root, CancellationToken cancellationToken)
    {
        var type = root[JsonNames.Type];
        if (type.Is("agent_settled"u8))
        {
            return true;
        }

        if (type.Is("message_end"u8))
        {
            ReadEnd(root[JsonNames.Message]);
        }
        else if (type.Is("extension_ui_request"u8))
        {
            _ = CancelAsync(root[JsonNames.Id].GetString(), cancellationToken);
        }
        else if (sink is not null && type.Is("message_update"u8))
        {
            Stream(root["assistantMessageEvent"u8], sink);
        }
        else if (sink is not null && type.Is("tool_execution_start"u8))
        {
            sink.Activity(new(root["toolName"u8].GetString(), ToolDetail.Describe(root["args"u8], process.Line.Span)));
        }

        return false;
    }

    /// <summary>Reads how an answer of the model ended.</summary>
    /// <param name="message">The answer.</param>
    private void ReadEnd(JsonCursor message)
    {
        if (!message["role"u8].Is("assistant"u8))
        {
            return;
        }

        var error = message["errorMessage"u8].GetString();
        _problem = message["stopReason"u8].Is("error"u8) ? $"The model gave an error. {error}" : string.Empty;
        var usage = message["usage"u8];
        sink?.Usage(new(usage[JsonNames.Input].GetInt64(), usage["output"u8].GetInt64()));
    }

    /// <summary>Closes a question of an extension, since nobody sees it.</summary>
    /// <param name="id">The number of the question.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    /// <returns>A task that completes when the answer is sent.</returns>
    private async Task CancelAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            await process.WriteAsync(
                id,
                static (writer, question) =>
                {
                    writer.WriteString(JsonNames.Type, "extension_ui_response");
                    writer.WriteString(JsonNames.Id, question);
                    writer.WriteBoolean("cancelled", true);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Pi has stopped. The reader of its output reports that.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }
}
