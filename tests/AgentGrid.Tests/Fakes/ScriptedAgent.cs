// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>
/// Stands in for the program of an agent. It answers each message with the messages of a script.
/// A message is a line, or a text after its length. The answers have the form in which it was asked.
/// Between its lines the agent writes notes for people, as real ones do now and then.
/// </summary>
/// <param name="script">Gets the answers to a message.</param>
internal sealed class ScriptedAgent(Func<JsonElement, IEnumerable<string>> script)
{
    /// <summary>What stands for the number of the last prompt in a script.</summary>
    private const string Turn = "@turn";

    /// <summary>What stands before the length of a text.</summary>
    private const string LengthHeader = "Content-Length: ";

    /// <summary>What the agent writes for people.</summary>
    private const string Note = "[note] A newer version is available.\n\n";

    /// <summary>Writes the text of the answers.</summary>
    private static readonly UTF8Encoding _encoding = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Gets the messages the agent received.</summary>
    public ConcurrentQueue<JsonElement> Received { get; } = [];

    /// <summary>Gets the arguments of each start.</summary>
    public ConcurrentQueue<string> Starts { get; } = [];

    /// <summary>Gets the arguments the agent was started with the last time.</summary>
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
        Starts.Enqueue(Arguments);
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

    /// <summary>Reads the next message.</summary>
    /// <param name="reader">The input. Each character is one byte.</param>
    /// <returns>The message, or null at the end of the input, and whether its length was announced.</returns>
    /// <exception cref="InvalidDataException">The text does not follow its length as it should.</exception>
    private static async Task<(string? Message, bool HasLength)> ReadAsync(StreamReader reader)
    {
        var line = await reader.ReadLineAsync();
        var hasLength = line?.StartsWith(LengthHeader, StringComparison.Ordinal) is true;
        if (hasLength)
        {
            var content = new char[int.Parse(line.AsSpan(LengthHeader.Length), CultureInfo.InvariantCulture)];
            if (await reader.ReadLineAsync() is not "")
            {
                throw new InvalidDataException("The text does not follow after an empty line.");
            }

            line = await reader.ReadBlockAsync(content) == content.Length ? new(content) : null;
        }

        return (line is null ? null : Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(line)), hasLength);
    }

    /// <summary>Answers until the input ends.</summary>
    /// <param name="input">The input.</param>
    /// <param name="output">The output.</param>
    /// <returns>A task that completes when the input ends.</returns>
    private async Task ServeAsync(Stream input, Stream output)
    {
        var turn = string.Empty;
        using var reader = new StreamReader(input, Encoding.Latin1, detectEncodingFromByteOrderMarks: false);
        await using var target = output;
        while (await ReadAsync(reader) is ({ } text, var hasLength))
        {
            using var document = JsonDocument.Parse(text);
            var message = document.RootElement.Clone();
            Received.Enqueue(message);
            if (message.TryGetProperty("method", out var method) && method.GetString() == "session/prompt")
            {
                turn = message.GetProperty("id").GetRawText();
            }

            if (!hasLength)
            {
                await target.WriteAsync(_encoding.GetBytes(Note));
            }

            foreach (var answer in script(message))
            {
                var content = answer.Replace(Turn, turn, StringComparison.Ordinal);
                await target.WriteAsync(_encoding.GetBytes(hasLength ? $"{LengthHeader}{_encoding.GetByteCount(content)}\r\n\r\n{content}" : $"{content}\n"));
                await target.FlushAsync();
            }
        }
    }
}
