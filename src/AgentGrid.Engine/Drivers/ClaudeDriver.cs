// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs Claude Code through its streaming JSON mode.</summary>
internal sealed class ClaudeDriver : IAgentDriver
{
    /// <summary>The identifier of the first control request.</summary>
    private const string InitializeId = "agentgrid-init";

    /// <summary>The largest image Claude accepts. Larger ones are only mentioned with their path.</summary>
    private const int MaxImage = 3_500_000;

    /// <summary>The arguments every start needs.</summary>
    private static readonly string[] _streaming =
    [
        "-p",
        "--input-format",
        "stream-json",
        "--output-format",
        "stream-json",
        "--verbose",
    ];

    /// <summary>The arguments that keep a probe from starting tools, hooks or a saved conversation.</summary>
    private static readonly string[] _probing =
    [
        .. _streaming,
        "--strict-mcp-config",
        "--no-session-persistence",
        "--settings",
        """{"disableAllHooks":true}""",
    ];

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Claude;

    /// <inheritdoc/>
    public string CommandName => "claude";

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var version = await AgentVersion.ReadAsync(agent, cancellationToken).ConfigureAwait(false);
        await using var process = AgentProcess.Start(agent, Path.GetTempPath(), _probing);
        await InitializeAsync(process, string.Empty, cancellationToken).ConfigureAwait(false);
        var servers = await ToolLists.ReadClaudeServersAsync(agent, cancellationToken).ConfigureAwait(false);
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            var root = new JsonCursor(process.Line.Span);
            if (root[JsonNames.Type].Is(JsonNames.ControlResponse))
            {
                return Describe(agent, version, root[JsonNames.Response][JsonNames.Response]) with { Servers = servers };
            }
        }

        var problem = await process.DescribeExitAsync().ConfigureAwait(false);
        return new(agent.Id, Kind, agent.Name, version, problem, [], default);
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        await using var process = AgentProcess.Start(agent, request.WorkingDirectory, CreateArguments(request));
        await InitializeAsync(process, request.Instructions, cancellationToken).ConfigureAwait(false);
        var images = await ReadImagesAsync(request, cancellationToken).ConfigureAwait(false);
        await process.WriteAsync((request.Prompt, images), WritePrompt, cancellationToken).ConfigureAwait(false);
        var limit = new LimitWatch();
        while (await process.ReadLineAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Handle(process, sink, limit, cancellationToken) is { } outcome)
            {
                return outcome;
            }
        }

        return RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Chooses the arguments for a run. They apply to this process only and change no settings.</summary>
    /// <param name="request">The run.</param>
    /// <returns>The arguments.</returns>
    internal static List<string> CreateArguments(RunRequest request)
    {
        List<string> arguments = [.. _streaming, "--include-partial-messages", "--permission-prompt-tool", "stdio"];
        arguments.Add("--permission-mode");
        arguments.Add(request.Permission switch
        {
            PermissionLevel.ReadOnly => "plan",
            PermissionLevel.AutoEdit => "acceptEdits",
            PermissionLevel.Full => "bypassPermissions",
            _ => "default",
        });
        Add(arguments, "--model", request.Model);
        Add(arguments, "--effort", request.Effort);
        Add(arguments, "--resume", request.SessionId);
        if (request.Files.Length > 0)
        {
            Add(arguments, "--add-dir", Path.GetDirectoryName(request.Files[0])!);
        }

        return arguments;
    }

    /// <summary>Adds an option that has a value.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="name">The option.</param>
    /// <param name="value">The value, or an empty string to leave the agent's own default.</param>
    private static void Add(List<string> arguments, string name, string value)
    {
        if (value.Length == 0)
        {
            return;
        }

        arguments.Add(name);
        arguments.Add(value);
    }

    /// <summary>Opens the control channel. Instructions travel here rather than on the command line.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="instructions">The extra instructions.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the request is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task InitializeAsync(AgentProcess process, string instructions, CancellationToken cancellationToken) => process.WriteAsync(
        instructions,
        static (writer, extra) =>
        {
            writer.WriteString(JsonNames.Type, "control_request");
            writer.WriteString(JsonNames.RequestId, InitializeId);
            writer.WriteStartObject(JsonNames.Request);
            writer.WriteString(JsonNames.Subtype, "initialize");
            if (extra.Length > 0)
            {
                writer.WriteString("appendSystemPrompt", extra);
            }

            writer.WriteEndObject();
        },
        cancellationToken);

    /// <summary>Reads the attached images that are small enough to send along.</summary>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The media type and content of each image.</returns>
    private static async Task<List<(string MediaType, byte[] Content)>> ReadImagesAsync(RunRequest request, CancellationToken cancellationToken)
    {
        var images = new List<(string MediaType, byte[] Content)>();
        for (var index = 0; index < request.Files.Length; index++)
        {
            var attachment = request.Attachments[index];
            if (attachment.IsImage && attachment.Size <= MaxImage)
            {
                images.Add((attachment.MediaType, await File.ReadAllBytesAsync(request.Files[index], cancellationToken).ConfigureAwait(false)));
            }
        }

        return images;
    }

    /// <summary>Writes the task.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="task">The task and its images.</param>
    private static void WritePrompt(Utf8JsonWriter writer, (string Prompt, List<(string MediaType, byte[] Content)> Images) task)
    {
        writer.WriteString(JsonNames.Type, "user");
        writer.WriteStartObject(JsonNames.Message);
        writer.WriteString("role", "user");
        writer.WriteStartArray(JsonNames.Content);
        foreach (var (mediaType, content) in task.Images)
        {
            writer.WriteStartObject();
            writer.WriteString(JsonNames.Type, "image");
            writer.WriteStartObject("source");
            writer.WriteString(JsonNames.Type, "base64");
            writer.WriteString("media_type", mediaType);
            writer.WriteBase64String("data", content);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteStartObject();
        writer.WriteString(JsonNames.Type, "text");
        writer.WriteString("text", task.Prompt);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Handles one line of output.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="sink">Receives progress.</param>
    /// <param name="limit">Remembers the usage limit.</param>
    /// <param name="cancellationToken">Stops an open question.</param>
    /// <returns>The outcome when the line ends the turn.</returns>
    private static RunOutcome? Handle(AgentProcess process, IRunSink sink, LimitWatch limit, CancellationToken cancellationToken)
    {
        var line = process.Line.Span;
        var root = new JsonCursor(line);
        var type = root[JsonNames.Type];
        if (type.Is("stream_event"u8))
        {
            StreamDelta(root["event"u8]["delta"u8], sink);
        }
        else if (type.Is("assistant"u8))
        {
            ReportTools(root[JsonNames.Message][JsonNames.Content], line, sink);
        }
        else if (type.Is("system"u8) && root[JsonNames.Subtype].Is("init"u8))
        {
            sink.Session(root["session_id"u8].GetString());
            ReportServers(root["mcp_servers"u8], sink);
            sink.Started();
        }
        else if (type.Is("rate_limit_event"u8))
        {
            limit.ReadClaude(root["rate_limit_info"u8]);
        }
        else if (type.Is("control_request"u8))
        {
            Ask(process, root, line, sink, cancellationToken);
        }
        else if (type.Is(JsonNames.ControlResponse) && root[JsonNames.Response][JsonNames.Subtype].Is("error"u8))
        {
            return RunOutcome.Failure(root[JsonNames.Response]["error"u8].GetString());
        }
        else if (type.Is("result"u8))
        {
            return Finish(root, sink, limit);
        }

        return null;
    }

    /// <summary>Reports which MCP servers work.</summary>
    /// <param name="servers">The servers.</param>
    /// <param name="sink">Receives the servers.</param>
    private static void ReportServers(JsonCursor servers, IRunSink sink)
    {
        while (servers.MoveNext(out var server))
        {
            var status = server[JsonNames.Status];
            sink.Server(server["name"u8].GetString(), status.Is("connected"u8) || status.Is("pending"u8));
        }
    }

    /// <summary>Forwards streamed text.</summary>
    /// <param name="delta">The change.</param>
    /// <param name="sink">Receives the text.</param>
    private static void StreamDelta(JsonCursor delta, IRunSink sink)
    {
        if (delta[JsonNames.Type].Is("text_delta"u8))
        {
            delta["text"u8].Stream(sink, OutputChannel.Answer);
        }
        else if (delta[JsonNames.Type].Is("thinking_delta"u8))
        {
            delta["thinking"u8].Stream(sink, OutputChannel.Reasoning);
        }
    }

    /// <summary>Reports the tools a message uses.</summary>
    /// <param name="content">The content of the message.</param>
    /// <param name="line">The whole line.</param>
    /// <param name="sink">Receives the activity.</param>
    private static void ReportTools(JsonCursor content, ReadOnlySpan<byte> line, IRunSink sink)
    {
        if (content.Token != JsonTokenType.StartArray)
        {
            return;
        }

        while (content.MoveNext(out var block))
        {
            if (block[JsonNames.Type].Is("tool_use"u8))
            {
                sink.Activity(new(block["name"u8].GetString(), ToolDetail.Describe(block[JsonNames.Input], line)));
            }
        }
    }

    /// <summary>Asks a person and sends the answer back while the agent keeps working.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="root">The request.</param>
    /// <param name="line">The whole line.</param>
    /// <param name="sink">Asks the person.</param>
    /// <param name="cancellationToken">Withdraws the question.</param>
    private static void Ask(AgentProcess process, JsonCursor root, ReadOnlySpan<byte> line, IRunSink sink, CancellationToken cancellationToken)
    {
        var request = root[JsonNames.Request];
        if (!request[JsonNames.Subtype].Is("can_use_tool"u8))
        {
            return;
        }

        var input = request[JsonNames.Input];
        var activity = new RunActivity(request["tool_name"u8].GetString(), ToolDetail.Describe(input, line));
        _ = AnswerAsync(process, root[JsonNames.RequestId].GetString(), input.CopyRaw(line), sink.ApproveAsync(activity, cancellationToken), cancellationToken);
    }

    /// <summary>Sends an answer to the agent.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="requestId">The question.</param>
    /// <param name="input">The tool's input, which is handed back unchanged.</param>
    /// <param name="decision">The person's decision.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>A task that ends when the answer is sent.</returns>
    private static async Task AnswerAsync(
        AgentProcess process,
        string requestId,
        byte[] input,
        Task<bool> decision,
        CancellationToken cancellationToken)
    {
        try
        {
            var allowed = await decision.ConfigureAwait(false);
            await process.WriteAsync((requestId, input, allowed), WriteAnswer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The run ended while the question was open, so nobody needs the answer.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Writes an answer.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="state">The question, the tool's input and the decision.</param>
    private static void WriteAnswer(Utf8JsonWriter writer, (string RequestId, byte[] Input, bool Allowed) state)
    {
        writer.WriteString(JsonNames.Type, JsonNames.ControlResponse);
        writer.WriteStartObject(JsonNames.Response);
        writer.WriteString(JsonNames.Subtype, "success");
        writer.WriteString(JsonNames.RequestId, state.RequestId);
        writer.WriteStartObject(JsonNames.Response);
        writer.WriteString("behavior", state.Allowed ? "allow" : "deny");
        if (state.Allowed)
        {
            writer.WritePropertyName("updatedInput");
            writer.WriteRawValue(state.Input, skipInputValidation: true);
        }
        else
        {
            writer.WriteString(JsonNames.Message, "The user declined this action.");
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    /// <summary>Reads how the turn ended.</summary>
    /// <param name="root">The result message.</param>
    /// <param name="sink">Receives the usage.</param>
    /// <param name="limit">Remembers the usage limit.</param>
    /// <returns>The outcome.</returns>
    private static RunOutcome Finish(JsonCursor root, IRunSink sink, LimitWatch limit)
    {
        var usage = root["usage"u8];
        var input = usage["input_tokens"u8].GetInt64()
            + usage["cache_read_input_tokens"u8].GetInt64()
            + usage["cache_creation_input_tokens"u8].GetInt64();
        sink.Usage(new(input, usage["output_tokens"u8].GetInt64()));
        if (root["is_error"u8].Token != JsonTokenType.True)
        {
            return RunOutcome.Success;
        }

        var message = root["result"u8].GetString();
        return limit.Fail(message.Length > 0 ? message : root[JsonNames.Subtype].GetString(), isLimit: false);
    }

    /// <summary>Describes what the agent offers.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">The version.</param>
    /// <param name="answer">The answer to the first control request.</param>
    /// <returns>The description.</returns>
    private static AgentInstallation Describe(AgentSpec agent, string version, JsonCursor answer)
    {
        var models = new List<ModelInfo>();
        var list = answer["models"u8];
        while (list.MoveNext(out var model))
        {
            var id = model["value"u8].GetString();
            var efforts = JsonLists.ReadStrings(model["supportedEffortLevels"u8]);
            models.Add(new(id, model["displayName"u8].GetString(), model["description"u8].GetString(), id == "default", efforts));
        }

        var isSignedOut = answer["account"u8]["tokenSource"u8].Is("none"u8);
        return new(agent.Id, agent.Kind, agent.Name, version, isSignedOut ? "Sign in to Claude on this node first." : string.Empty, [.. models], default)
        {
            Skills = ToolLists.ReadSkills(answer["commands"u8]),
        };
    }
}
