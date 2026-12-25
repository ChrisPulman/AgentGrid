// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Follows one turn of Codex and of the helpers that it starts. They report through the same connection.</summary>
/// <param name="process">The agent.</param>
/// <param name="sink">Receives progress.</param>
/// <param name="helperPatience">How long helpers may be silent after the end of the turn before they are stopped.</param>
internal sealed class CodexTurn(AgentProcess process, IRunSink sink, TimeSpan helperPatience)
{
    /// <summary>The identifier of the request that opens a conversation.</summary>
    internal const int ThreadId = 2;

    /// <summary>The JSON-RPC code for a method that is not supported.</summary>
    private const int MethodNotFound = -32_601;

    /// <summary>Remembers the usage limit.</summary>
    private readonly LimitWatch _limit = new();

    /// <summary>The tokens of each conversation: those from before this run, and all.</summary>
    private readonly Dictionary<string, (RunUsage Before, RunUsage Total)> _usage = [];

    /// <summary>The conversations of the helpers that are at work.</summary>
    private readonly HashSet<string> _helpers = [];

    /// <summary>The files of each edit. Codex names them before it asks about them.</summary>
    private readonly Dictionary<string, string> _edits = [];

    /// <summary>The conversation as it is in the messages.</summary>
    private byte[] _thread = [];

    /// <summary>The message that Codex writes, or nothing when a tool was shown after it.</summary>
    private byte[] _message = [];

    /// <summary>Whether Codex has begun with the task.</summary>
    private bool _hasBegun;

    /// <summary>The number of questions that wait for a person.</summary>
    private int _questions;

    /// <summary>Gets the conversation, or an empty string until it is open.</summary>
    public string Thread { get; private set; } = string.Empty;

    /// <summary>Gets how the turn ended, or null while Codex works. Helpers can still be at work after it.</summary>
    public RunOutcome? Outcome { get; private set; }

    /// <summary>Gets how long to wait for the next line, or <see langword="null"/> while the turn goes on or a person has to answer.</summary>
    public TimeSpan? Patience => Outcome is null || Volatile.Read(ref _questions) > 0 ? null : helperPatience;

    /// <summary>Gets the name of the member with the conversation of a message.</summary>
    private static ReadOnlySpan<byte> ThreadMember => "threadId"u8;

    /// <summary>Gets the name of the member with new text.</summary>
    private static ReadOnlySpan<byte> TextMember => "delta"u8;

    /// <summary>Handles one line of output.</summary>
    /// <param name="cancellationToken">Stops an open question.</param>
    /// <returns>The outcome once Codex and its helpers have ended.</returns>
    internal RunOutcome? Handle(CancellationToken cancellationToken)
    {
        var line = process.Line.Span;
        var root = new JsonCursor(line);
        var method = root[JsonNames.Method];
        if (!method.Exists)
        {
            HandleAnswer(root);
        }
        else if (root[JsonNames.Id].Exists)
        {
            HandleQuestion(root, line, cancellationToken);
        }
        else
        {
            HandleNews(method, root[JsonNames.Params]);
        }

        return _helpers.Count == 0 ? Outcome : null;
    }

    /// <summary>Reads what a kind of error says about the account.</summary>
    /// <param name="kind">The kind of error.</param>
    /// <returns>The state of the account.</returns>
    private static AccountState ReadKind(string kind) => kind switch
    {
        "usageLimitExceeded" or "rateLimitExceeded" => AccountState.UsedUpForNow,
        _ => kind.EndsWith("SpendLimitExceeded", StringComparison.Ordinal) ? AccountState.NoCredits : AccountState.Unknown,
    };

    /// <summary>Describes what a command needs. Codex gives no command when it only asks for the network.</summary>
    /// <param name="question">The question.</param>
    /// <returns>The description.</returns>
    private static string DescribeCommand(JsonCursor question)
    {
        var host = question["networkApprovalContext"u8]["host"u8].GetString();
        var text = $"{question["command"u8].GetString()}{(host.Length > 0 ? $"\nConnect to {host}" : string.Empty)}".Trim();
        return text.Length > 0 ? text : question["reason"u8].GetString();
    }

    /// <summary>Reads how many tokens were used.</summary>
    /// <param name="tokens">A cursor on the numbers.</param>
    /// <returns>The tokens.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RunUsage ReadTokens(JsonCursor tokens) => new(tokens["inputTokens"u8].GetInt64(), tokens["outputTokens"u8].GetInt64());

    /// <summary>Writes an answer.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="state">The question and the decision.</param>
    private static void WriteAnswer(Utf8JsonWriter writer, (byte[] Id, bool? Allowed) state)
    {
        writer.WritePropertyName(JsonNames.Id);
        writer.WriteRawValue(state.Id, skipInputValidation: true);
        if (state.Allowed is { } allowed)
        {
            writer.WriteStartObject(JsonNames.Result);
            writer.WriteString("decision", allowed ? "accept" : "decline");
        }
        else
        {
            writer.WriteStartObject(JsonNames.Error);
            writer.WriteNumber("code", MethodNotFound);
            writer.WriteString(JsonNames.Message, "AgentGrid does not support this request.");
        }

        writer.WriteEndObject();
    }

    /// <summary>Sends an answer to the agent.</summary>
    /// <param name="id">The question.</param>
    /// <param name="decision">The person's decision, or <see langword="null"/> when AgentGrid cannot answer.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    private async Task AnswerAsync(byte[] id, Task<bool>? decision, CancellationToken cancellationToken)
    {
        try
        {
            bool? allowed = decision is null ? null : await WaitAsync(decision).ConfigureAwait(false);
            await process.WriteAsync((id, allowed), WriteAnswer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The run ended while the question was open, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Waits for a person. A helper that has asked is silent until then, which must not end the run.</summary>
    /// <param name="decision">The person's decision.</param>
    /// <returns>The decision.</returns>
    private async Task<bool> WaitAsync(Task<bool> decision)
    {
        _ = Interlocked.Increment(ref _questions);
        try
        {
            return await decision.ConfigureAwait(false);
        }
        finally
        {
            _ = Interlocked.Decrement(ref _questions);
        }
    }

    /// <summary>Handles the answer to one of our requests.</summary>
    /// <param name="root">The answer.</param>
    private void HandleAnswer(JsonCursor root)
    {
        if (root[JsonNames.Error].Exists)
        {
            Outcome = _limit.Fail(root[JsonNames.Error][JsonNames.Message].GetString());
        }
        else if (root[JsonNames.Id].GetInt64() == ThreadId)
        {
            Thread = root[JsonNames.Result]["thread"u8][JsonNames.Id].GetString();
            _thread = Encoding.UTF8.GetBytes(Thread);
        }
    }

    /// <summary>Handles a message about the work.</summary>
    /// <param name="method">The kind of message.</param>
    /// <param name="parameters">The message.</param>
    private void HandleNews(JsonCursor method, JsonCursor parameters)
    {
        var thread = parameters[ThreadMember];
        var isHelper = thread.Exists && !thread.Is(_thread);
        if (method.Is("turn/started"u8) || method.Is("turn/completed"u8))
        {
            HandleTurn(isHelper ? thread.GetString() : string.Empty, method.Is("turn/started"u8), parameters["turn"u8]);
        }
        else if (method.Is("item/started"u8))
        {
            ReportItem(parameters["item"u8]);
        }
        else if (isHelper && parameters[TextMember].Exists)
        {
            // The helper tells this to Codex, which uses it for its own answer.
            sink.Working();
        }
        else if (method.Is("item/agentMessage/delta"u8))
        {
            Separate(parameters["itemId"u8]);
            parameters[TextMember].Stream(sink, OutputChannel.Answer);
        }
        else if (method.Is("item/reasoning/summaryTextDelta"u8))
        {
            parameters[TextMember].Stream(sink, OutputChannel.Reasoning);
        }
        else
        {
            HandleState(method, parameters);
        }
    }

    /// <summary>Notes that a turn begins or ends.</summary>
    /// <param name="helper">The conversation of the helper, or an empty string for that of the run.</param>
    /// <param name="isStart">Whether it begins.</param>
    /// <param name="turn">The turn.</param>
    private void HandleTurn(string helper, bool isStart, JsonCursor turn)
    {
        if (helper.Length == 0)
        {
            _hasBegun = true;
            Outcome = isStart ? null : Finish(turn);
        }
        else if (isStart)
        {
            _ = _helpers.Add(helper);
        }
        else
        {
            _ = _helpers.Remove(helper);
        }
    }

    /// <summary>Handles news about the account and the tools.</summary>
    /// <param name="method">The kind of news.</param>
    /// <param name="parameters">The news.</param>
    private void HandleState(JsonCursor method, JsonCursor parameters)
    {
        if (method.Is("thread/tokenUsage/updated"u8))
        {
            CountTokens(parameters[ThreadMember].GetString(), parameters["tokenUsage"u8]);
        }
        else if (method.Is("account/rateLimits/updated"u8))
        {
            _limit.ReadCodex(parameters["rateLimits"u8]);
        }
        else if (method.Is("mcpServer/startupStatus/updated"u8))
        {
            var status = parameters[JsonNames.Status];
            sink.Server(parameters["name"u8].GetString(), !status.Is("failed"u8) && !status.Is("cancelled"u8));
        }
    }

    /// <summary>Adds up the tokens that all conversations have used in this run. Codex counts the earlier turns of a conversation as well.</summary>
    /// <param name="thread">The conversation of the report.</param>
    /// <param name="report">The report.</param>
    private void CountTokens(string thread, JsonCursor report)
    {
        var total = ReadTokens(report["total"u8]);
        if (!_usage.TryGetValue(thread, out var known))
        {
            // The first report has the first request of this run in it, unless it comes before the work begins.
            var last = _hasBegun ? ReadTokens(report["last"u8]) : default;
            known.Before = new(total.InputTokens - last.InputTokens, total.OutputTokens - last.OutputTokens);
        }

        _usage[thread] = (known.Before, total);
        var (input, output) = (0L, 0L);
        foreach (var (before, all) in _usage.Values)
        {
            input += all.InputTokens - before.InputTokens;
            output += all.OutputTokens - before.OutputTokens;
        }

        sink.Usage(new(input, output));
    }

    /// <summary>Puts an empty line between two messages, unless a tool was shown between them.</summary>
    /// <param name="message">The message that the next text belongs to.</param>
    private void Separate(JsonCursor message)
    {
        if (message.Is(_message))
        {
            return;
        }

        if (_message.Length > 0)
        {
            sink.Text(OutputChannel.Answer, "\n\n"u8);
        }

        _message = Encoding.UTF8.GetBytes(message.GetString());
    }

    /// <summary>Reads how the turn ended.</summary>
    /// <param name="turn">The turn.</param>
    /// <returns>The outcome.</returns>
    private RunOutcome Finish(JsonCursor turn)
    {
        if (turn[JsonNames.Status].Is("completed"u8))
        {
            return RunOutcome.Success;
        }

        var message = turn[JsonNames.Error][JsonNames.Message].GetString();
        var kind = turn[JsonNames.Error]["codexErrorInfo"u8];
        var state = kind.Token == JsonTokenType.String ? ReadKind(kind.GetString()) : AccountState.Unknown;
        return _limit.Fail(message.Length > 0 ? message : $"The turn was {turn[JsonNames.Status].GetString()}.", state);
    }

    /// <summary>Reports a tool.</summary>
    /// <param name="item">The item that started.</param>
    private void ReportItem(JsonCursor item)
    {
        var type = item["type"u8];
        if (type.Is("commandExecution"u8))
        {
            Report("Command", item["command"u8].GetString());
        }
        else if (type.Is("fileChange"u8))
        {
            var files = string.Join('\n', JsonLists.ReadStrings(item["changes"u8], "path"u8));
            _edits[item[JsonNames.Id].GetString()] = files;
            Report("Edit", files);
        }
        else if (type.Is("mcpToolCall"u8))
        {
            Report(item["server"u8].GetString(), item["tool"u8].GetString());
        }
        else if (type.Is("webSearch"u8))
        {
            Report("Web search", item["query"u8].GetString());
        }
    }

    /// <summary>Shows a tool.</summary>
    /// <param name="title">What it is.</param>
    /// <param name="detail">What it does.</param>
    private void Report(string title, string detail)
    {
        _message = [];
        sink.Activity(new(title, detail));
    }

    /// <summary>Handles a question from the agent.</summary>
    /// <param name="root">The question.</param>
    /// <param name="line">The whole line.</param>
    /// <param name="cancellationToken">Withdraws the question.</param>
    private void HandleQuestion(JsonCursor root, ReadOnlySpan<byte> line, CancellationToken cancellationToken)
    {
        var id = root[JsonNames.Id].CopyRaw(line);
        var parameters = root[JsonNames.Params];
        Task<bool>? decision = null;
        if (root[JsonNames.Method].Is("item/commandExecution/requestApproval"u8))
        {
            decision = sink.ApproveAsync(new("Command", DescribeCommand(parameters)), cancellationToken);
        }
        else if (root[JsonNames.Method].Is("item/fileChange/requestApproval"u8))
        {
            var files = _edits.GetValueOrDefault(parameters["itemId"u8].GetString(), string.Empty);
            decision = sink.ApproveAsync(new("Edit", $"{files}\n{parameters["reason"u8].GetString()}".Trim()), cancellationToken);
        }

        _ = AnswerAsync(id, decision, cancellationToken);
    }
}
