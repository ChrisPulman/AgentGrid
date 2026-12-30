// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Follows one run of Claude Code. Claude can give an answer while helpers still work, and a better one when they are done.</summary>
/// <param name="process">The agent.</param>
/// <param name="sink">Receives progress.</param>
/// <param name="permission">What Claude may do without asking a person.</param>
internal sealed partial class ClaudeTurn(AgentProcess process, IRunSink sink, PermissionLevel permission)
{
    /// <summary>The name of the mode in which Claude runs a whole workflow.</summary>
    private const string Ultracode = "Ultracode";

    /// <summary>The usual time that Claude may take to go on.</summary>
    private static readonly TimeSpan UsualPause = TimeSpan.FromSeconds(15);

    /// <summary>The usual time that a command may go on.</summary>
    private static readonly TimeSpan UsualCommandPatience = TimeSpan.FromMinutes(2);

    /// <summary>Remembers the usage limit.</summary>
    private readonly LimitWatch _limit = new();

    /// <summary>What the helpers last reported.</summary>
    private readonly Dictionary<string, string> _reports = [];

    /// <summary>What Claude does now.</summary>
    private Activity _activity;

    /// <summary>The number of helpers at work.</summary>
    private int _helpers;

    /// <summary>The number of commands that Claude has left running.</summary>
    private int _commands;

    /// <summary>The tokens of the first answer.</summary>
    private RunUsage _first;

    /// <summary>What the conversation had used in all after the first answer. A conversation that is continued counts its earlier turns.</summary>
    private RunUsage _before;

    /// <summary>Whether Claude is writing an answer now.</summary>
    private bool _isAnswering;

    /// <summary>Whether Claude has said that it is done before it has given its answer.</summary>
    private bool _isOwed;

    /// <summary>Whether Claude has written any text.</summary>
    private bool _hasText;

    /// <summary>The message that comes in pieces, or an empty string when Claude does not name it.</summary>
    private string _streamed = string.Empty;

    /// <summary>The size of the text that has come in pieces since the last whole text.</summary>
    private int _pieces;

    /// <summary>The conversation, or an empty string before Claude has accepted the task.</summary>
    private string _session = string.Empty;

    /// <summary>Whether the next text belongs to a further answer.</summary>
    private bool _needsBreak;

    /// <summary>What Claude does.</summary>
    private enum Activity
    {
        /// <summary>This version does not say.</summary>
        Unknown = 0,

        /// <summary>It works, or something it has left running does.</summary>
        Working = 1,

        /// <summary>It has nothing left to do.</summary>
        Idle = 2,

        /// <summary>It waits for a person.</summary>
        Asking = 3,
    }

    /// <summary>Gets how long Claude may take to go on after its last helper is done.</summary>
    public TimeSpan Pause { get; init; } = UsualPause;

    /// <summary>Gets how long a command may go on after the answer. It can be a test whose result Claude still wants, or a server that never ends.</summary>
    public TimeSpan CommandPatience { get; init; } = UsualCommandPatience;

    /// <summary>Gets how the last answer ended, or <see langword="null"/> before the first one.</summary>
    public RunOutcome? Outcome { get; private set; }

    /// <summary>Gets how long to wait for the next line, or <see langword="null"/> while Claude is at work.</summary>
    public TimeSpan? Patience => this switch
    {
        { Outcome: null } or { _isAnswering: true } or { _helpers: > 0 } or { _activity: Activity.Asking } or { _activity: Activity.Working, _commands: 0 } => null,
        { _commands: > 0 } => CommandPatience,
        _ => Pause,
    };

    /// <summary>Gets the name of the message with an answer.</summary>
    private static ReadOnlySpan<byte> Answer => "result"u8;

    /// <summary>Handles one line of output.</summary>
    /// <param name="cancellationToken">Stops an open question.</param>
    /// <returns>The outcome when the line ends the run.</returns>
    internal RunOutcome? Handle(CancellationToken cancellationToken)
    {
        if (!process.IsMessage)
        {
            return null;
        }

        var line = process.Line.Span;
        var root = new JsonCursor(line);
        var type = root[JsonNames.Type];
        if (type.Is("control_request"u8))
        {
            Ask(root, line, cancellationToken);
        }
        else if (type.Is(JsonNames.ControlResponse))
        {
            return ReadControlAnswer(root[JsonNames.Response]);
        }
        else
        {
            Follow(type, root, line);
        }

        // The state and the last answer can come in either order. After the end of a helper Claude goes on, so that alone ends nothing.
        var isEnd = type.Is(Answer)
            ? _activity is Activity.Unknown or Activity.Idle
            : _activity == Activity.Idle && !_isOwed && root[JsonNames.Subtype].Is("session_state_changed"u8);
        return isEnd && _helpers + _commands == 0 ? Outcome : null;
    }

    /// <summary>Counts what goes on beside Claude. Its own upkeep does not count.</summary>
    /// <param name="tasks">The helpers and commands.</param>
    /// <returns>The number of helpers and that of commands.</returns>
    private static (int Helpers, int Commands) Count(JsonCursor tasks)
    {
        var (helpers, commands) = (0, 0);
        while (tasks.MoveNext(out var task))
        {
            if (task["ambient"u8].Token == JsonTokenType.True)
            {
                continue;
            }

            var isCommand = task["task_type"u8].Is("local_bash"u8);
            helpers += isCommand ? 0 : 1;
            commands += isCommand ? 1 : 0;
        }

        return (helpers, commands);
    }

    /// <summary>Adds up what all models have used, also those of the helpers.</summary>
    /// <param name="models">The models.</param>
    /// <returns>The tokens.</returns>
    private static RunUsage AddUp(JsonCursor models)
    {
        var (input, output) = (0L, 0L);
        long? cached = 0;
        while (models.MoveNext(out _, out var model))
        {
            var cacheRead = model["cacheReadInputTokens"u8];
            input += model["inputTokens"u8].GetInt64() + cacheRead.GetInt64() + model["cacheCreationInputTokens"u8].GetInt64();
            output += model["outputTokens"u8].GetInt64();
            cached += cacheRead.Token == JsonTokenType.Number ? cacheRead.GetInt64() : null;
        }

        return new(input, output, cached);
    }

    /// <summary>Checks whether a message is from Claude itself and not from one of its helpers.</summary>
    /// <param name="root">The message.</param>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsOwn(JsonCursor root) => !root["parent_tool_use_id"u8].Exists;

    /// <summary>Writes that AgentGrid does not know a request.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="requestId">The request.</param>
    private static void WriteRefusal(Utf8JsonWriter writer, string requestId)
    {
        writer.WriteString(JsonNames.Type, JsonNames.ControlResponse);
        writer.WriteStartObject(JsonNames.Response);
        writer.WriteString(JsonNames.Subtype, JsonNames.Error);
        writer.WriteString(JsonNames.RequestId, requestId);
        writer.WriteString(JsonNames.Error, "AgentGrid does not support this request.");
        writer.WriteEndObject();
    }

    /// <summary>Writes an answer.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="state">The question, the tool's input and the decision.</param>
    private static void WriteAnswer(Utf8JsonWriter writer, (string RequestId, byte[] Input, bool HasQuestions, RunAnswer Answer) state)
    {
        writer.WriteString(JsonNames.Type, JsonNames.ControlResponse);
        writer.WriteStartObject(JsonNames.Response);
        writer.WriteString(JsonNames.Subtype, "success");
        writer.WriteString(JsonNames.RequestId, state.RequestId);
        writer.WriteStartObject(JsonNames.Response);
        writer.WriteString("behavior", state.Answer.IsAllowed ? "allow" : "deny");
        if (!state.Answer.IsAllowed)
        {
            writer.WriteString(JsonNames.Message, state.HasQuestions ? "The user does not want to answer. Go on without it." : "The user declined this action.");
        }
        else
        {
            writer.WritePropertyName("updatedInput");
            if (state.HasQuestions)
            {
                QuestionList.WriteInput(writer, state.Input, state.Answer);
            }
            else
            {
                writer.WriteRawValue(state.Input, skipInputValidation: true);
            }
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Handles what Claude says and does.</summary>
    /// <param name="type">The kind of message.</param>
    /// <param name="root">The message.</param>
    /// <param name="line">The whole line.</param>
    private void Follow(JsonCursor type, JsonCursor root, ReadOnlySpan<byte> line)
    {
        FollowChildren(type, root, line);
        if (type.Is("stream_event"u8))
        {
            ReadPiece(root);
        }
        else if (type.Is("assistant"u8))
        {
            _limit.ReadClaudeError(root[JsonNames.Error]);
            ReadMessage(root, line);
        }
        else if (type.Is("system"u8))
        {
            HandleState(root);
        }
        else if (type.Is("rate_limit_event"u8))
        {
            _limit.ReadClaude(root["rate_limit_info"u8]);
        }
        else if (type.Is(Answer))
        {
            Outcome = Finish(root);
            (_needsBreak, _isAnswering, _isOwed) = (_hasText, false, false);
        }
    }

    /// <summary>Handles news about the run.</summary>
    /// <param name="root">The news.</param>
    private void HandleState(JsonCursor root)
    {
        var kind = root[JsonNames.Subtype];
        if (kind.Is("init"u8))
        {
            Start(root);
        }
        else if (kind.Is("session_state_changed"u8))
        {
            ReadActivity(root["state"u8]);
        }
        else if (kind.Is("background_tasks_changed"u8))
        {
            (_helpers, _commands) = Count(root["tasks"u8]);
        }
        else if (kind.Is("task_started"u8) || kind.Is("task_progress"u8))
        {
            ReportHelper(root);
        }
    }

    /// <summary>Reads what Claude does now.</summary>
    /// <param name="state">The name of its state.</param>
    private void ReadActivity(JsonCursor state)
    {
        if (state.Is("idle"u8))
        {
            // The end of the answer can still be on its way.
            (_activity, _isOwed, _isAnswering) = (Activity.Idle, _isOwed || _isAnswering, false);
            return;
        }

        _activity = state.Is("requires_action"u8) ? Activity.Asking : Activity.Working;
    }

    /// <summary>Reports that Claude has accepted the task. It says so again before each further answer.</summary>
    /// <param name="root">The report.</param>
    private void Start(JsonCursor root)
    {
        _isAnswering = true;
        if (_session.Length > 0)
        {
            return;
        }

        _session = root["session_id"u8].GetString();
        sink.Session(_session);
        var servers = root["mcp_servers"u8];
        while (servers.MoveNext(out var server))
        {
            var status = server[JsonNames.Status];
            sink.Server(server["name"u8].GetString(), status.Is("connected"u8) || status.Is("pending"u8));
        }

        sink.Started();
    }

    /// <summary>Reports what a helper does. It also shows that the run is alive while Claude itself is silent.</summary>
    /// <param name="root">The report.</param>
    private void ReportHelper(JsonCursor root)
    {
        var workflow = root["workflow_name"u8].GetString();
        if (root["ambient"u8].Token == JsonTokenType.True || root["task_type"u8].Is("local_bash"u8))
        {
            return;
        }

        var id = root["task_id"u8].GetString();
        var text = root["description"u8].GetString();
        if (text.Length == 0 || _reports.GetValueOrDefault(id) == text)
        {
            sink.Working();
            return;
        }

        _reports[id] = text;
        sink.Activity(new(workflow.Length > 0 ? $"Workflow {workflow}" : "Helper", text));
    }

    /// <summary>Forwards a piece of a message.</summary>
    /// <param name="root">The report.</param>
    private void ReadPiece(JsonCursor root)
    {
        if (!IsOwn(root))
        {
            sink.Working();
            return;
        }

        var change = root["event"u8];
        var delta = change["delta"u8];
        if (delta[JsonNames.Type].Is("text_delta"u8))
        {
            var text = delta["text"u8];
            _pieces += text.Length;
            Write(text);
        }
        else if (delta[JsonNames.Type].Is("thinking_delta"u8))
        {
            delta["thinking"u8].Stream(sink, OutputChannel.Reasoning);
        }
        else if (change[JsonNames.Type].Is("message_start"u8))
        {
            _streamed = change[JsonNames.Message][JsonNames.Id].GetString();
        }
    }

    /// <summary>Adds to the answer.</summary>
    /// <param name="text">The text.</param>
    private void Write(JsonCursor text)
    {
        if (text.Token != JsonTokenType.String || text.Is([]))
        {
            return;
        }

        if (_needsBreak)
        {
            _needsBreak = false;
            sink.Text(OutputChannel.Answer, "\n\n"u8);
        }

        _hasText = true;
        text.Stream(sink, OutputChannel.Answer);
    }

    /// <summary>Reads a whole message: the tools it uses, and its text when that did not come in pieces.</summary>
    /// <param name="root">The report.</param>
    /// <param name="line">The whole line.</param>
    private void ReadMessage(JsonCursor root, ReadOnlySpan<byte> line)
    {
        var message = root[JsonNames.Message];
        var isOwn = IsOwn(root);
        _isAnswering |= isOwn;

        // What Claude says itself about a problem is in the last report too.
        var isAnswer = isOwn && !root[JsonNames.Error].Exists && !message["model"u8].Is("<synthetic>"u8);
        var content = message[JsonNames.Content];
        while (content.MoveNext(out var block))
        {
            if (block[JsonNames.Type].Is("tool_use"u8))
            {
                sink.Activity(new(block["name"u8].GetString(), ToolDetail.Describe(block[JsonNames.Input], line)));
            }
            else if (isAnswer && block[JsonNames.Type].Is("text"u8))
            {
                Complete(message[JsonNames.Id], block["text"u8]);
            }
        }
    }

    /// <summary>Adds a whole text to the answer when it did not come in pieces. Claude asks for a whole message when the connection breaks in the middle of one.</summary>
    /// <param name="message">The identifier of the message.</param>
    /// <param name="text">The text.</param>
    private void Complete(JsonCursor message, JsonCursor text)
    {
        var isKnown = _pieces > 0 && (_pieces == text.Length || _streamed.Length == 0 || message.GetString() == _streamed);
        _pieces = 0;
        if (isKnown)
        {
            return;
        }

        _needsBreak |= _hasText;
        Write(text);
    }

    /// <summary>Handles the answer to one of AgentGrid's requests.</summary>
    /// <param name="response">The answer.</param>
    /// <returns>The outcome when the run cannot begin.</returns>
    private RunOutcome? ReadAnswer(JsonCursor response)
    {
        var isError = response[JsonNames.Subtype].Is("error"u8);
        if (response[JsonNames.RequestId].Is("agentgrid-settings"u8))
        {
            if (isError || response[JsonNames.Response]["applied"u8]["ultracode"u8].Token != JsonTokenType.True)
            {
                sink.Activity(new(Ultracode, "Claude works without Ultracode: this version, model or account does not have it, or workflows are turned off in Claude's own settings."));
            }

            return null;
        }

        return isError ? RunOutcome.Failure(response[JsonNames.Error].GetString()) : null;
    }

    /// <summary>Decides whether Claude's question goes to a person. With AutoEdit Claude only asks because no rule of its settings allows the tool, and that is not worth an answer.</summary>
    /// <param name="request">The question.</param>
    /// <returns>Whether a person has to decide.</returns>
    private bool NeedsPerson(JsonCursor request)
    {
        if (permission != PermissionLevel.AutoEdit || request["requires_user_interaction"u8].Token == JsonTokenType.True || request["blocked_path"u8].GetString().Length > 0)
        {
            return true;
        }

        // These are reasons of Claude's own: a rule or a hook of the user, a check of what is dangerous, and a file outside the project.
        return request["tool_name"u8].Is("ExitPlanMode"u8)
            || request["decision_reason_type"u8].GetString() is "rule" or "hook" or "safetyCheck" or "classifier" or "workingDir";
    }

    /// <summary>Asks a person and sends the answer back while the agent keeps working.</summary>
    /// <param name="root">The request.</param>
    /// <param name="line">The whole line.</param>
    /// <param name="cancellationToken">Withdraws the question.</param>
    private void Ask(JsonCursor root, ReadOnlySpan<byte> line, CancellationToken cancellationToken)
    {
        var request = root[JsonNames.Request];
        var requestId = root[JsonNames.RequestId].GetString();
        if (!request[JsonNames.Subtype].Is("can_use_tool"u8))
        {
            // Claude waits for an answer to everything it asks.
            _ = SendAsync(requestId, WriteRefusal, cancellationToken);
            return;
        }

        var input = request[JsonNames.Input];
        var tool = request["tool_name"u8];
        var questions = tool.Is("AskUserQuestion"u8) ? QuestionList.Read(input["questions"u8]) : [];
        var activity = questions.Length > 0 ? new RunActivity("Question", questions[0].Text) : new(tool.GetString(), ToolDetail.Describe(input, line));
        var answer = questions.Length > 0 || NeedsPerson(request)
            ? sink.AskAsync(new(activity, questions) { IsClarification = questions.Length > 0 }, cancellationToken)
            : Task.FromResult(new RunAnswer(IsAllowed: true, []));

        _ = AnswerAsync(requestId, input.CopyRaw(line), questions.Length > 0, answer, cancellationToken);
    }

    /// <summary>Sends the decision of a person to the agent.</summary>
    /// <param name="requestId">The question.</param>
    /// <param name="input">The tool's input, which is handed back.</param>
    /// <param name="hasQuestions">Whether Claude wants to know something.</param>
    /// <param name="decision">The person's decision.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task AnswerAsync(string requestId, byte[] input, bool hasQuestions, Task<RunAnswer> decision, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await decision.ConfigureAwait(false);
            await SendAsync((requestId, input, hasQuestions, answer), WriteAnswer, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            // The run ended while the question was open, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Sends an answer to the agent.</summary>
    /// <typeparam name="TState">The type of the answer.</typeparam>
    /// <param name="state">The answer.</param>
    /// <param name="write">Writes it.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private async Task SendAsync<TState>(TState state, Action<Utf8JsonWriter, TState> write, CancellationToken cancellationToken)
    {
        try
        {
            await process.WriteAsync(state, write, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The run has ended, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Reads how an answer ended.</summary>
    /// <param name="root">The result message.</param>
    /// <returns>The outcome.</returns>
    private RunOutcome Finish(JsonCursor root)
    {
        var total = AddUp(root["modelUsage"u8]);
        if (Outcome is null)
        {
            var usage = root["usage"u8];
            var cacheRead = usage["cache_read_input_tokens"u8];
            _before = total;
            _first = new(
                usage["input_tokens"u8].GetInt64() + cacheRead.GetInt64() + usage["cache_creation_input_tokens"u8].GetInt64(),
                usage["output_tokens"u8].GetInt64(),
                cacheRead.Token == JsonTokenType.Number ? cacheRead.GetInt64() : null);
        }

        var cached = Outcome is null ? _first.CachedInputTokens : _first.CachedInputTokens + total.CachedInputTokens - _before.CachedInputTokens;
        sink.Usage(new(_first.InputTokens + total.InputTokens - _before.InputTokens, _first.OutputTokens + total.OutputTokens - _before.OutputTokens, cached));
        if (root["is_error"u8].Token != JsonTokenType.True && !root[JsonNames.Subtype].StartsWith(JsonNames.Error))
        {
            if (!_hasText)
            {
                // The answer to a command of Claude itself, such as /context, can come only here.
                Write(root[JsonNames.Result]);
            }

            return RunOutcome.Success;
        }

        // An answer can be there as well as the reason why it is not complete.
        var message = root["errors"u8].MoveNext(out var error) ? error.GetString() : string.Empty;
        message = message.Length > 0 ? message : root[JsonNames.Result].GetString();
        return _limit.Fail(message.Length > 0 ? message : root[JsonNames.Subtype].GetString());
    }
}
