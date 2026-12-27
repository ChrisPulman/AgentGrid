// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads the events that the command line of Codex writes about a turn.</summary>
/// <param name="sink">Receives the output.</param>
/// <param name="session">The conversation that goes on, or an empty string.</param>
internal sealed class CodexCloudTurn(IRunSink sink, string session)
{
    /// <summary>The property with the text of an item.</summary>
    private const string Command = "Command";

    /// <summary>Gets the conversation.</summary>
    public string Session { get; private set; } = session;

    /// <summary>Gets a value indicating whether the turn is complete.</summary>
    public bool IsDone { get; private set; }

    /// <summary>Gets what went wrong, or an empty string.</summary>
    public string Problem { get; private set; } = string.Empty;

    /// <summary>Handles an event.</summary>
    /// <param name="line">The event.</param>
    internal void Handle(ReadOnlySpan<byte> line)
    {
        var message = new JsonCursor(line);
        switch (message["type"u8].GetString())
        {
            case "thread.started":
                {
                    Session = message["thread_id"u8].GetString();
                    sink.Session(Session);
                    sink.Started();
                    break;
                }

            case "item.started":
                {
                    ShowStart(message["item"u8]);
                    break;
                }

            case "item.completed":
                {
                    ShowEnd(message["item"u8]);
                    break;
                }

            case "turn.completed":
                {
                    var usage = message["usage"u8];
                    sink.Usage(new(usage["input_tokens"u8].GetInt64(), usage["output_tokens"u8].GetInt64()));
                    (IsDone, Problem) = (true, string.Empty);
                    break;
                }

            case "turn.failed":
                {
                    Problem = Describe(message["error"u8]["message"u8].GetString());
                    break;
                }

            case "error":
                {
                    // Codex also reports what it tries again. The end of the turn tells whether that worked.
                    Problem = Describe(message["message"u8].GetString());
                    break;
                }

            default:
                {
                    sink.Working();
                    break;
                }
        }
    }

    /// <summary>Makes sure that a problem has words.</summary>
    /// <param name="text">What Codex says.</param>
    /// <returns>The words.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string Describe(string text) => text.Length > 0 ? text : "Codex has stopped in the cloud and does not say why.";

    /// <summary>Shows what the agent begins.</summary>
    /// <param name="item">The item.</param>
    private void ShowStart(JsonCursor item)
    {
        if (item["type"u8].Is("command_execution"u8))
        {
            sink.Activity(new(Command, item["command"u8].GetString()));
            return;
        }

        sink.Working();
    }

    /// <summary>Shows what the agent has finished.</summary>
    /// <param name="item">The item.</param>
    private void ShowEnd(JsonCursor item)
    {
        if (item["type"u8].Is("agent_message"u8))
        {
            item["text"u8].Stream(sink, OutputChannel.Answer);
            sink.Text(OutputChannel.Answer, "\n\n"u8);
        }
        else if (item["type"u8].Is("reasoning"u8))
        {
            item["text"u8].Stream(sink, OutputChannel.Reasoning);
            sink.Text(OutputChannel.Reasoning, "\n\n"u8);
        }
        else
        {
            sink.Working();
        }
    }
}
