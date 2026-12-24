// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Stands in for the program of an agent. It answers each line with the lines of a script.</summary>
/// <param name="script">Gets the answers to a message.</param>
internal sealed class ScriptedAgent(Func<JsonElement, IEnumerable<string>> script)
{
    /// <summary>What stands for the number of the last prompt in a script.</summary>
    private const string Turn = "@turn";

    /// <summary>Gets the messages the agent received.</summary>
    public ConcurrentQueue<JsonElement> Received { get; } = [];

    /// <summary>Gets the arguments the agent was started with.</summary>
    public string Arguments { get; private set; } = string.Empty;

    /// <summary>Gets the folder the agent was started in.</summary>
    public string Folder { get; private set; } = string.Empty;

    /// <summary>Gets the agent as it was started.</summary>
    public AgentSpec? Agent { get; private set; }

    /// <summary>Starts the agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The working folder.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The connection to it.</returns>
    internal AgentProcess Start(AgentSpec agent, string folder, IEnumerable<string> arguments)
    {
        Agent = agent;
        Folder = folder;
        Arguments = string.Join(' ', arguments);
        var input = new Pipe();
        var output = new Pipe();
        _ = ServeAsync(input.Reader.AsStream(), output.Writer.AsStream());
        return new(input.Writer.AsStream(), output.Reader.AsStream());
    }

    /// <summary>Finds a message the agent received.</summary>
    /// <param name="method">The call.</param>
    /// <returns>The messages with that call.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal JsonElement[] Find(string method) =>
        Array.FindAll(Received.ToArray(), message => message.TryGetProperty(nameof(method), out var name) && name.GetString() == method);

    /// <summary>Answers until the input ends.</summary>
    /// <param name="input">The input.</param>
    /// <param name="output">The output.</param>
    /// <returns>A task that completes when the input ends.</returns>
    private async Task ServeAsync(Stream input, Stream output)
    {
        var turn = string.Empty;
        using var reader = new StreamReader(input);
        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true, NewLine = "\n" };
        while (await reader.ReadLineAsync() is { } line)
        {
            using var document = JsonDocument.Parse(line);
            var message = document.RootElement.Clone();
            Received.Enqueue(message);
            if (message.TryGetProperty("method", out var method) && method.GetString() == "session/prompt")
            {
                turn = message.GetProperty("id").GetRawText();
            }

            foreach (var answer in script(message))
            {
                await writer.WriteLineAsync(answer.Replace(Turn, turn, StringComparison.Ordinal));
            }
        }
    }
}
