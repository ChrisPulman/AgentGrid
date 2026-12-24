// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs Codex through its app server.</summary>
internal sealed class CodexDriver : IAgentDriver
{
    /// <summary>The identifier of the greeting.</summary>
    private const int InitializeId = 1;

    /// <summary>The identifier of the request that opens a conversation.</summary>
    private const int ThreadId = 2;

    /// <summary>The identifier of the request that starts the turn.</summary>
    private const int TurnId = 3;

    /// <summary>The identifier of the request for the account.</summary>
    private const int AccountId = 4;

    /// <summary>The identifier of the request for usage limits.</summary>
    private const int LimitsId = 5;

    /// <summary>The JSON-RPC code for a method that is not supported.</summary>
    private const int MethodNotFound = -32_601;

    /// <summary>The arguments that start the app server.</summary>
    private static readonly string[] _arguments = ["app-server"];

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Codex;

    /// <inheritdoc/>
    public string CommandName => "codex";

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var version = await AgentVersion.ReadAsync(agent, cancellationToken).ConfigureAwait(false);
        await using var process = AgentProcess.Start(agent, Path.GetTempPath(), _arguments);
        await InitializeAsync(process, cancellationToken).ConfigureAwait(false);
        await RequestAsync(process, AccountId, "account/read", cancellationToken).ConfigureAwait(false);
        await RequestAsync(process, LimitsId, "account/rateLimits/read", cancellationToken).ConfigureAwait(false);
        await RequestAsync(process, ThreadId, "model/list", cancellationToken).ConfigureAwait(false);
        var problem = string.Empty;
        var limit = new LimitWatch();
        ModelInfo[]? models = null;
        var hasLimits = false;
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            var root = new JsonCursor(process.Line.Span);
            var result = root[JsonNames.Result];
            switch (root[JsonNames.Id].GetInt64())
            {
                case AccountId when result["requiresOpenaiAuth"u8].Token == JsonTokenType.True && !result["account"u8].Exists:
                {
                    problem = "Sign in to Codex on this node first.";
                    break;
                }

                case ThreadId:
                {
                    models = ReadModels(result["data"u8]);
                    break;
                }

                case LimitsId:
                {
                    // An account that is not a subscription has no limits to read. That is fine.
                    limit.ReadCodex(result["rateLimits"u8]);
                    hasLimits = true;
                    break;
                }
            }

            if (hasLimits && models is not null)
            {
                return new(agent.Id, Kind, agent.Name, version, problem, models, limit.LimitedUntil);
            }
        }

        return new(agent.Id, Kind, agent.Name, version, await process.DescribeExitAsync().ConfigureAwait(false), [], default);
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        await using var process = AgentProcess.Start(agent, request.WorkingDirectory, _arguments);
        await InitializeAsync(process, cancellationToken).ConfigureAwait(false);
        await process.WriteAsync(request, WriteThread, cancellationToken).ConfigureAwait(false);
        var limit = new LimitWatch();
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            var (thread, outcome) = Handle(process, sink, limit, cancellationToken);
            if (outcome is { } ended)
            {
                return ended;
            }

            if (thread.Length == 0)
            {
                continue;
            }

            sink.Session(thread);
            await process.WriteAsync((thread, request), WriteTurn, cancellationToken).ConfigureAwait(false);
            sink.Started();
        }

        return RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Greets the app server.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the greeting is sent.</returns>
    private static async Task InitializeAsync(AgentProcess process, CancellationToken cancellationToken)
    {
        await process.WriteAsync(
            InitializeId,
            static (writer, id) =>
            {
                writer.WriteNumber(JsonNames.Id, id);
                writer.WriteString(JsonNames.Method, "initialize");
                writer.WriteStartObject(JsonNames.Params);
                writer.WriteStartObject("clientInfo");
                writer.WriteString("name", "agentgrid");
                writer.WriteString("title", "AgentGrid");
                writer.WriteString("version", "1.0.0");
                writer.WriteEndObject();
                writer.WriteEndObject();
            },
            cancellationToken).ConfigureAwait(false);
        await process.WriteAsync(0, static (writer, _) => writer.WriteString(JsonNames.Method, "initialized"), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a request that has no input.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="method">The method.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task RequestAsync(AgentProcess process, int id, string method, CancellationToken cancellationToken) => process.WriteAsync(
        (id, method),
        static (writer, state) =>
        {
            writer.WriteNumber(JsonNames.Id, state.id);
            writer.WriteString(JsonNames.Method, state.method);
            writer.WriteStartObject(JsonNames.Params);
            writer.WriteEndObject();
        },
        cancellationToken);

    /// <summary>Writes the request that opens a conversation. Its settings apply to this conversation only.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="request">The run.</param>
    private static void WriteThread(Utf8JsonWriter writer, RunRequest request)
    {
        writer.WriteNumber(JsonNames.Id, ThreadId);
        writer.WriteString(JsonNames.Method, request.SessionId.Length > 0 ? "thread/resume" : "thread/start");
        writer.WriteStartObject(JsonNames.Params);
        Write(writer, "threadId", request.SessionId);
        if (request.SessionId.Length > 0)
        {
            // The old messages are not shown, so they need not be sent.
            writer.WriteBoolean("excludeTurns", true);
        }

        Write(writer, "model", request.Model);
        Write(writer, "developerInstructions", request.Instructions);
        writer.WriteString("cwd", request.WorkingDirectory);
        var (approval, sandbox) = request.Permission switch
        {
            PermissionLevel.ReadOnly => ("never", "read-only"),
            PermissionLevel.AutoEdit => ("on-request", "workspace-write"),
            PermissionLevel.Full => ("never", "danger-full-access"),

            // Reading is free. For anything that writes, the agent has to ask to leave the read-only sandbox.
            _ => ("on-request", "read-only"),
        };
        writer.WriteString("approvalPolicy", approval);
        writer.WriteString("sandbox", sandbox);
        writer.WriteEndObject();
    }

    /// <summary>Writes the request that starts the turn.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="state">The conversation and the run.</param>
    private static void WriteTurn(Utf8JsonWriter writer, (string Thread, RunRequest Request) state)
    {
        writer.WriteNumber(JsonNames.Id, TurnId);
        writer.WriteString(JsonNames.Method, "turn/start");
        writer.WriteStartObject(JsonNames.Params);
        writer.WriteString("threadId", state.Thread);
        Write(writer, "effort", state.Request.Effort);
        writer.WriteStartArray("input");
        writer.WriteStartObject();
        writer.WriteString("type", "text");
        writer.WriteString("text", state.Request.Prompt);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Writes a value unless it is empty, which leaves the agent's own default.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="name">The property.</param>
    /// <param name="value">The value.</param>
    private static void Write(Utf8JsonWriter writer, string name, string value)
    {
        if (value.Length > 0)
        {
            writer.WriteString(name, value);
        }
    }

    /// <summary>Handles one line of output.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="sink">Receives progress.</param>
    /// <param name="limit">Remembers the usage limit.</param>
    /// <param name="cancellationToken">Stops an open question.</param>
    /// <returns>The conversation once it is open, and the outcome once the turn ends.</returns>
    private static (string Thread, RunOutcome? Outcome) Handle(AgentProcess process, IRunSink sink, LimitWatch limit, CancellationToken cancellationToken)
    {
        var line = process.Line.Span;
        var root = new JsonCursor(line);
        var method = root[JsonNames.Method];
        var parameters = root[JsonNames.Params];
        if (!method.Exists)
        {
            return HandleAnswer(root, limit);
        }

        if (root[JsonNames.Id].Exists)
        {
            HandleQuestion(process, root, line, sink, cancellationToken);
        }
        else if (method.Is("item/agentMessage/delta"u8))
        {
            parameters["delta"u8].Stream(sink, OutputChannel.Answer);
        }
        else if (method.Is("item/reasoning/summaryTextDelta"u8))
        {
            parameters["delta"u8].Stream(sink, OutputChannel.Reasoning);
        }
        else if (method.Is("item/started"u8))
        {
            ReportItem(parameters["item"u8], sink);
        }
        else if (method.Is("thread/tokenUsage/updated"u8))
        {
            var total = parameters["tokenUsage"u8]["total"u8];
            sink.Usage(new(total["inputTokens"u8].GetInt64(), total["outputTokens"u8].GetInt64()));
        }
        else if (method.Is("account/rateLimits/updated"u8))
        {
            limit.ReadCodex(parameters["rateLimits"u8]);
        }
        else if (method.Is("turn/completed"u8))
        {
            return (string.Empty, Finish(parameters["turn"u8], limit));
        }

        return (string.Empty, null);
    }

    /// <summary>Handles the answer to one of our requests.</summary>
    /// <param name="root">The answer.</param>
    /// <param name="limit">Remembers the usage limit.</param>
    /// <returns>The conversation once it is open, or a failure.</returns>
    private static (string Thread, RunOutcome? Outcome) HandleAnswer(JsonCursor root, LimitWatch limit)
    {
        if (root[JsonNames.Error].Exists)
        {
            return (string.Empty, limit.Fail(root[JsonNames.Error][JsonNames.Message].GetString(), isLimit: false));
        }

        return root[JsonNames.Id].GetInt64() == ThreadId
            ? (root[JsonNames.Result]["thread"u8][JsonNames.Id].GetString(), null)
            : (string.Empty, null);
    }

    /// <summary>Reads how the turn ended.</summary>
    /// <param name="turn">The turn.</param>
    /// <param name="limit">Remembers the usage limit.</param>
    /// <returns>The outcome.</returns>
    private static RunOutcome Finish(JsonCursor turn, LimitWatch limit)
    {
        if (turn["status"u8].Is("completed"u8))
        {
            return RunOutcome.Success;
        }

        var message = turn[JsonNames.Error][JsonNames.Message].GetString();
        var isLimit = turn[JsonNames.Error]["codexErrorInfo"u8].Is("usageLimitExceeded"u8);
        return limit.Fail(message.Length > 0 ? message : $"The turn was {turn["status"u8].GetString()}.", isLimit);
    }

    /// <summary>Reports a tool.</summary>
    /// <param name="item">The item that started.</param>
    /// <param name="sink">Receives the activity.</param>
    private static void ReportItem(JsonCursor item, IRunSink sink)
    {
        var type = item["type"u8];
        if (type.Is("commandExecution"u8))
        {
            sink.Activity(new("Command", item["command"u8].GetString()));
        }
        else if (type.Is("fileChange"u8))
        {
            sink.Activity(new("Edit", string.Join('\n', JsonLists.ReadStrings(item["changes"u8], "path"u8))));
        }
        else if (type.Is("mcpToolCall"u8))
        {
            sink.Activity(new(item["server"u8].GetString(), item["tool"u8].GetString()));
        }
        else if (type.Is("webSearch"u8))
        {
            sink.Activity(new("Web search", item["query"u8].GetString()));
        }
    }

    /// <summary>Handles a question from the agent.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="root">The question.</param>
    /// <param name="line">The whole line.</param>
    /// <param name="sink">Asks the person.</param>
    /// <param name="cancellationToken">Withdraws the question.</param>
    private static void HandleQuestion(AgentProcess process, JsonCursor root, ReadOnlySpan<byte> line, IRunSink sink, CancellationToken cancellationToken)
    {
        var id = root[JsonNames.Id].CopyRaw(line);
        var parameters = root[JsonNames.Params];
        Task<bool>? decision = null;
        if (root[JsonNames.Method].Is("item/commandExecution/requestApproval"u8))
        {
            decision = sink.ApproveAsync(new("Command", parameters["command"u8].GetString()), cancellationToken);
        }
        else if (root[JsonNames.Method].Is("item/fileChange/requestApproval"u8))
        {
            decision = sink.ApproveAsync(new("Edit", parameters["reason"u8].GetString()), cancellationToken);
        }

        _ = AnswerAsync(process, id, decision, cancellationToken);
    }

    /// <summary>Sends an answer to the agent.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="id">The question.</param>
    /// <param name="decision">The person's decision, or <see langword="null"/> when AgentGrid cannot answer.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    private static async Task AnswerAsync(AgentProcess process, byte[] id, Task<bool>? decision, CancellationToken cancellationToken)
    {
        try
        {
            bool? allowed = decision is null ? null : await decision.ConfigureAwait(false);
            await process.WriteAsync((id, allowed), WriteAnswer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The run ended while the question was open, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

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

    /// <summary>Reads the models the agent offers.</summary>
    /// <param name="list">The models.</param>
    /// <returns>The models that are not hidden.</returns>
    private static ModelInfo[] ReadModels(JsonCursor list)
    {
        var models = new List<ModelInfo>();
        while (list.MoveNext(out var model))
        {
            if (model["hidden"u8].Token == JsonTokenType.True)
            {
                continue;
            }

            models.Add(new(
                model[JsonNames.Id].GetString(),
                model["displayName"u8].GetString(),
                model["description"u8].GetString(),
                model["isDefault"u8].Token == JsonTokenType.True,
                JsonLists.ReadStrings(model["supportedReasoningEfforts"u8], "reasoningEffort"u8)));
        }

        return [.. models];
    }
}
