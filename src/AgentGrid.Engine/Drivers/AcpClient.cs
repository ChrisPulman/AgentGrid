// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Talks to an agent with the Agent Client Protocol. It makes one call at a time and handles what the agent reports in between.</summary>
/// <param name="process">The agent.</param>
/// <param name="access">What the agent may do.</param>
/// <param name="sink">Receives the output, or null when nobody needs it.</param>
internal sealed class AcpClient(AgentProcess process, AcpAccess access, IRunSink? sink)
{
    /// <summary>The number of an error for a call that is not known.</summary>
    private const int MethodNotFound = -32_601;

    /// <summary>What an agent writes when it wants somebody to sign in with a browser.</summary>
    private static readonly byte[][] _signInTexts = [[.. "link to authenticate"u8], [.. "No browser is available"u8]];

    /// <summary>The tools the agent has used.</summary>
    private readonly Dictionary<string, AcpToolCall> _tools = [];

    /// <summary>The number of the last call.</summary>
    private int _call;

    /// <summary>The changes a person has allowed and the agent has not made yet.</summary>
    private int _allowedEdits;

    /// <summary>Gets the settings of the session.</summary>
    public AcpOptions Options { get; } = new();

    /// <summary>Gets the commands and skills the agent has listed, or null when it has not listed them yet.</summary>
    public SkillInfo[]? Skills { get; private set; }

    /// <summary>Gets the provider commands including provider-specific names.</summary>
    public SkillInfo[] Commands { get; private set; } = [];

    /// <summary>Gets why the agent gave up, or null when it did not. Copilot ends such a turn like a finished one.</summary>
    public CopilotFailure? Failure { get; private set; }

    /// <summary>Gets the answer to the last call.</summary>
    public JsonCursor Result => new JsonCursor(process.Line.Span)[JsonNames.Result];

    /// <summary>Gets the end of the answer when it reads like an error, or an empty string. Older versions of Copilot say nothing else about one.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether reports are ignored, because the agent repeats an old conversation.</summary>
    public bool IsRepeating { get; set; }

    /// <summary>Makes a call and waits for the answer.</summary>
    /// <typeparam name="TState">What the call is made of.</typeparam>
    /// <param name="method">The call.</param>
    /// <param name="state">The parts of the call.</param>
    /// <param name="write">Writes the parameters.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or null when the call worked.</returns>
    /// <exception cref="IOException">The agent has stopped.</exception>
    internal async Task<AcpError?> CallAsync<TState>(string method, TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        var call = ++_call;
        await process.WriteAsync(
            (call, method, state, write),
            static (writer, message) =>
            {
                writer.WriteString("jsonrpc", "2.0");
                writer.WriteNumber(JsonNames.Id, message.call);
                writer.WriteString(JsonNames.Method, message.method);
                writer.WriteStartObject(JsonNames.Params);
                message.write(writer, message.state);
                writer.WriteEndObject();
            },
            cancellationToken).ConfigureAwait(false);
        while (await process.ReadMessageAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Accept(call, cancellationToken))
            {
                return ReadError();
            }
        }

        throw new IOException(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Waits until the agent has listed its commands. It does so shortly after the session has begun, or never.</summary>
    /// <param name="patience">How long to wait.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that completes when the commands are known or the time is over.</returns>
    internal async Task WaitForSkillsAsync(TimeSpan patience, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience);
        try
        {
            while (Skills is null && await process.ReadMessageAsync(deadline.Token).ConfigureAwait(false))
            {
                _ = Accept(0, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Not every agent has commands.
            Skills = [];
        }
    }

    /// <summary>Writes the answer to a question about a tool.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The number of the question and the choice, which is null to refuse.</param>
    private static void WriteDecision(Utf8JsonWriter writer, (byte[] Id, string? Option) state)
    {
        WriteId(writer, state.Id);
        writer.WriteStartObject(JsonNames.Result);
        writer.WriteStartObject("outcome");
        writer.WriteString("outcome", state.Option is null ? "cancelled" : "selected");
        if (state.Option is not null)
        {
            writer.WriteString("optionId", state.Option);
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Writes the answer to a request AgentGrid does not know.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="id">The number of the request.</param>
    private static void WriteRefusal(Utf8JsonWriter writer, byte[] id)
    {
        WriteId(writer, id);
        writer.WriteStartObject(JsonNames.Error);
        writer.WriteNumber("code", MethodNotFound);
        writer.WriteString(JsonNames.Message, "AgentGrid does not support this request.");
        writer.WriteEndObject();
    }

    /// <summary>Writes the start of an answer.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="id">The number of the request, as the agent wrote it.</param>
    private static void WriteId(Utf8JsonWriter writer, byte[] id)
    {
        writer.WriteString("jsonrpc", "2.0");
        writer.WritePropertyName(JsonNames.Id);
        writer.WriteRawValue(id, skipInputValidation: true);
    }

    /// <summary>Finds the choice that fits a decision. A choice that lasts would change the agent's own rules, so it is not used.</summary>
    /// <param name="options">The choices.</param>
    /// <param name="isAllowed">The decision.</param>
    /// <returns>The choice, or null when there is none.</returns>
    private static string? FindChoice(JsonCursor options, bool isAllowed)
    {
        while (options.MoveNext(out var option))
        {
            if (option["kind"u8].Is(isAllowed ? "allow_once"u8 : "reject_once"u8))
            {
                return option["optionId"u8].GetString();
            }
        }

        return null;
    }

    /// <summary>Looks for a request to sign in, which some agents write as plain text while they wait for it.</summary>
    /// <param name="line">The line.</param>
    /// <exception cref="AuthenticationException">The agent waits for a sign-in.</exception>
    private static void CheckText(ReadOnlySpan<byte> line)
    {
        foreach (var text in _signInTexts)
        {
            if (line.IndexOf(text) >= 0)
            {
                throw new AuthenticationException("The agent is not signed in on this node.");
            }
        }
    }

    /// <summary>Handles a line.</summary>
    /// <param name="call">The call that waits for an answer.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    /// <returns>Whether the line is that answer.</returns>
    private bool Accept(int call, CancellationToken cancellationToken)
    {
        var line = process.Line.Span;
        if (!line.TrimStart(" \t\r"u8).StartsWith("{"u8))
        {
            CheckText(line);
            return false;
        }

        var root = new JsonCursor(line);
        var method = root[JsonNames.Method];
        if (!method.Exists)
        {
            return root[JsonNames.Id].GetInt64() == call;
        }

        if (root[JsonNames.Id].Exists)
        {
            Answer(root, line, cancellationToken);
        }
        else if (method.Is("session/update"u8))
        {
            Update(root[JsonNames.Params]["update"u8], line);
        }
        else if (method.Is("github.com/copilot/sessionEvent"u8))
        {
            ReadEvent(root[JsonNames.Params]);
        }

        return false;
    }

    /// <summary>Reads an event of Copilot. A helper's error is not one of the run, and after an error Copilot can go on.</summary>
    /// <param name="report">The event.</param>
    private void ReadEvent(JsonCursor report)
    {
        var type = report[JsonNames.Type];
        if (IsRepeating || report["agentId"u8].Exists)
        {
            return;
        }

        if (type.Is("session.error"u8))
        {
            Failure = CopilotFailure.Read(report["data"u8]);
        }
        else if (type.Is("assistant.turn_start"u8))
        {
            (Failure, LastError) = (null, string.Empty);
        }
    }

    /// <summary>Reads the error of the current line.</summary>
    /// <returns>The error, or null when there is none.</returns>
    private AcpError? ReadError()
    {
        var error = new JsonCursor(process.Line.Span)[JsonNames.Error];
        if (!error.Exists)
        {
            return null;
        }

        // Agents that did not expect the problem only call it an internal error, and give the reason in the details.
        var message = error[JsonNames.Message].GetString();
        var data = error["data"u8];
        var details = data.Token == JsonTokenType.String ? data.GetString() : data["details"u8].GetString();
        return new(error["code"u8].GetInt64(), details.Length == 0 || message.Contains(details, StringComparison.Ordinal) ? message : $"{message}: {details}");
    }

    /// <summary>Handles a report.</summary>
    /// <param name="update">The report.</param>
    /// <param name="line">The line that holds it.</param>
    private void Update(JsonCursor update, ReadOnlySpan<byte> line)
    {
        var type = update["sessionUpdate"u8];
        if (type.Is("available_commands_update"u8))
        {
            Skills = ToolLists.ReadSkills(update["availableCommands"u8]);
            Commands = ToolLists.ReadSkills(update["availableCommands"u8], commands: true);
        }
        else if (type.Is("config_option_update"u8))
        {
            Options.Read(update);
        }
        else if (sink is null || IsRepeating)
        {
            return;
        }
        else if (type.Is("agent_message_chunk"u8))
        {
            var text = update[JsonNames.Content]["text"u8];
            LastError = text.StartsWith("Error: "u8) ? text.GetString() : string.Empty;
            text.Stream(sink, OutputChannel.Answer);
        }
        else if (type.Is("agent_thought_chunk"u8))
        {
            update[JsonNames.Content]["text"u8].Stream(sink, OutputChannel.Reasoning);
        }
        else if (type.Is("tool_call"u8) || type.Is("tool_call_update"u8))
        {
            ReportTool(update, line, sink);
        }
    }

    /// <summary>Reports the use of a tool and checks that the agent has asked for a change.</summary>
    /// <param name="update">The report.</param>
    /// <param name="line">The line that holds it.</param>
    /// <param name="output">Receives the tool.</param>
    /// <exception cref="InvalidOperationException">The agent has changed the project without asking.</exception>
    private void ReportTool(JsonCursor update, ReadOnlySpan<byte> line, IRunSink output)
    {
        var tool = FindTool(update, line, out var isNew);
        if (isNew)
        {
            output.Activity(tool.Describe());
        }

        if (tool.IsDone || !update[JsonNames.Status].Is("completed"u8))
        {
            return;
        }

        // Some agents ask with another number than the change has, so each allowed change counts once.
        tool.IsDone = true;
        var isAllowed = tool.Kind == AcpToolKind.Edit && UseAllowedEdit();
        if (isAllowed || !access.IsBroken(tool))
        {
            return;
        }

        throw new InvalidOperationException(
            $"The agent changed a file without asking, so AgentGrid stopped it: {tool.Title}. Give this node more access, or change the agent's own settings so that it asks.");
    }

    /// <summary>Uses up one of the changes a person has allowed.</summary>
    /// <returns>Whether there was one.</returns>
    private bool UseAllowedEdit()
    {
        if (Interlocked.Decrement(ref _allowedEdits) >= 0)
        {
            return true;
        }

        _ = Interlocked.Increment(ref _allowedEdits);
        return false;
    }

    /// <summary>Finds a tool, and adds what a report says about it.</summary>
    /// <param name="report">The report.</param>
    /// <param name="line">The line that holds it.</param>
    /// <param name="isNew">Whether it is the first report.</param>
    /// <returns>The tool.</returns>
    private AcpToolCall FindTool(JsonCursor report, ReadOnlySpan<byte> line, out bool isNew)
    {
        var id = report["toolCallId"u8].GetString();
        isNew = !_tools.TryGetValue(id, out var tool);
        if (tool is null)
        {
            tool = new();
            _tools.Add(id, tool);
        }

        tool.Add(report, line, access.Folder);
        return tool;
    }

    /// <summary>Answers a request of the agent.</summary>
    /// <param name="root">The request.</param>
    /// <param name="line">The line that holds it.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    private void Answer(JsonCursor root, ReadOnlySpan<byte> line, CancellationToken cancellationToken)
    {
        var id = root[JsonNames.Id].CopyRaw(line);
        if (!root[JsonNames.Method].Is("session/request_permission"u8))
        {
            _ = SendAsync(id, WriteRefusal, cancellationToken);
            return;
        }

        var parameters = root[JsonNames.Params];
        var tool = FindTool(parameters["toolCall"u8], line, out _);
        tool.WasAsked = true;
        var choices = (Allow: FindChoice(parameters["options"u8], isAllowed: true), Deny: FindChoice(parameters["options"u8], isAllowed: false));
        var decision = access.Decide(tool) is { } isAllowed ? Task.FromResult(isAllowed) : sink?.ApproveAsync(tool.Describe(), cancellationToken);
        _ = DecideAsync(id, choices, tool.Kind, decision ?? Task.FromResult(false), cancellationToken);
    }

    /// <summary>Waits for a decision and sends it.</summary>
    /// <param name="id">The number of the question.</param>
    /// <param name="choices">The agent's names for yes and no.</param>
    /// <param name="kind">What the tool does.</param>
    /// <param name="decision">The decision.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    /// <returns>A task that completes when the answer is sent.</returns>
    private async Task DecideAsync(byte[] id, (string? Allow, string? Deny) choices, AcpToolKind kind, Task<bool> decision, CancellationToken cancellationToken)
    {
        try
        {
            var isAllowed = await decision.ConfigureAwait(false);
            if (isAllowed && kind == AcpToolKind.Edit)
            {
                _ = Interlocked.Increment(ref _allowedEdits);
            }

            await SendAsync((id, isAllowed ? choices.Allow : choices.Deny), WriteDecision, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            // The run ended while the question was open, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Sends an answer.</summary>
    /// <typeparam name="TState">What the answer is made of.</typeparam>
    /// <param name="state">The parts of the answer.</param>
    /// <param name="write">Writes it.</param>
    /// <param name="cancellationToken">Ends with the run.</param>
    /// <returns>A task that completes when the answer is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task SendAsync<TState>(TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        try
        {
            await process.WriteAsync(state, write, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The agent has stopped. The reader of its output reports that.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }
}
