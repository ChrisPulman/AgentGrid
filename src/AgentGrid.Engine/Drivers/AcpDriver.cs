// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs agents that speak the Agent Client Protocol, such as GitHub Copilot.</summary>
/// <param name="product">The product.</param>
/// <param name="start">Starts the agent in a folder, or null to start it as a program.</param>
internal sealed class AcpDriver(AgentProduct product, Func<AgentSpec, string, IEnumerable<string>, AgentProcess>? start = null) : IAgentDriver
{
    /// <summary>The version of the protocol.</summary>
    private const int ProtocolVersion = 1;

    /// <summary>The name of the member with the session.</summary>
    private const string SessionMember = "sessionId";

    /// <summary>How long an agent may take to list its commands.</summary>
    private static readonly TimeSpan SkillPatience = TimeSpan.FromSeconds(2);

    /// <summary>How long Copilot's server mode may take to answer. A busy computer needs much of it, and without a network Copilot tries for longer.</summary>
    private static readonly TimeSpan AnswerPatience = TimeSpan.FromSeconds(20);

    /// <summary>Starts an agent.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <inheritdoc/>
    public AgentKind Kind => product.Kind;

    /// <inheritdoc/>
    public string CommandName => product.Command;

    /// <summary>Gets how long an agent may take to list its commands.</summary>
    internal TimeSpan CommandPatience { get; init; } = SkillPatience;

    /// <summary>Gets how long Copilot's server mode may take to answer.</summary>
    internal TimeSpan ServerPatience { get; init; } = AnswerPatience;

    /// <summary>Gets a value indicating whether the product can say more about itself than the protocol does.</summary>
    private bool IsCopilot => product.Kind == AgentKind.Copilot;

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var folder = Path.GetTempPath();
        var answers = IsCopilot ? await AskCopilotAsync(agent, CopilotAnswers.AllQuestions, cancellationToken).ConfigureAwait(false) : new();
        if (answers.HasModels)
        {
            return answers.Describe(agent, await ToolLists.ReadModelAsync(agent, product, cancellationToken).ConfigureAwait(false)) with
            {
                Servers = await ReadServersAsync(agent, cancellationToken).ConfigureAwait(false),
            };
        }

        await using var process = Start(agent, folder, product.Arguments);
        try
        {
            // What Copilot has said about its account is right, even when it could not list its models.
            var found = await ProbeAsync(new(process, new(PermissionLevel.ReadOnly, folder), null), agent, folder, cancellationToken).ConfigureAwait(false);
            return found with { Account = answers.Account.State, LimitedUntil = answers.Account.LimitedUntil, Usage = answers.Account.Usage ?? [] };
        }
        catch (AuthenticationException exception)
        {
            var problem = new AcpError(AcpError.SignInNeeded, exception.Message).Describe(product.SignIn);
            return new(agent.Id, Kind, agent.Name, string.Empty, problem, [], default);
        }
    }

    /// <inheritdoc/>
    public async Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken) => IsCopilot
        ? (await AskCopilotAsync(agent, CopilotAnswers.AccountQuestions, cancellationToken).ConfigureAwait(false)).Account
        : default;

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if ((request.MemoryEndpoint.Length > 0 || request.SharedServers.Count > 0) && product.ServersFile.Length > 0)
        {
            var reserved = MemoryServer.Combine(request.MemoryEndpoint, request.SharedServers);
            await MemoryServer.CheckSettingsAsync(agent, product.HomeVariable, product.Home, product.ServersFile, cancellationToken, reserved).ConfigureAwait(false);
        }

        await using var process = Start(agent, request.WorkingDirectory, product.Arguments);
        var access = new AcpAccess(request.Permission, request.WorkingDirectory);
        var client = new AcpClient(process, access, sink);
        try
        {
            var outcome = await RunAsync(client, access, request, sink, cancellationToken).ConfigureAwait(false);
            return IsCopilot && (outcome.Reason == RunFailure.None || client.Failure is { IsLimit: true })
                ? await JudgeAsync(client, agent, cancellationToken).ConfigureAwait(false)
                : outcome;
        }
        catch (AuthenticationException exception)
        {
            return new AcpError(AcpError.SignInNeeded, exception.Message).End(product.SignIn);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            return RunOutcome.Failure(exception.Message);
        }
    }

    /// <summary>Reads how a prompt ended.</summary>
    /// <param name="result">The answer to the prompt.</param>
    /// <param name="sink">Receives the used tokens.</param>
    /// <returns>How the run ended.</returns>
    private static RunOutcome Finish(JsonCursor result, IRunSink sink)
    {
        var usage = result["usage"u8];
        if (usage.Exists)
        {
            sink.Usage(new(usage["inputTokens"u8].GetInt64(), usage["outputTokens"u8].GetInt64()));
        }

        var reason = result["stopReason"u8];
        return reason.Is("end_turn"u8)
            ? RunOutcome.Success
            : RunOutcome.Failure(reason.Is("refusal"u8) ? "The agent refused the task." : $"The agent stopped before it was done ({reason.GetString()}).");
    }

    /// <summary>Chooses the model and the effort, and makes the agent ask.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="access">What it may do.</param>
    /// <param name="session">The conversation.</param>
    /// <param name="request">The run.</param>
    /// <param name="sink">Hears about a wish that the agent cannot meet.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or null when everything is set.</returns>
    private static async Task<AcpError?> ConfigureAsync(AcpClient client, AcpAccess access, string session, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if (request.Model.Length > 0)
        {
            var error = client.Options.Model is { } model
                ? await SetAsync(client, session, model, request.Model, cancellationToken).ConfigureAwait(false)
                : new(0, "This agent does not let AgentGrid choose a model. Set the node to its default model.");
            if (error is not null)
            {
                return error;
            }
        }

        if (client.Options.Effort is { } effort && effort.Has(request.Effort))
        {
            if (await SetAsync(client, session, effort, request.Effort, cancellationToken).ConfigureAwait(false) is { } refused)
            {
                return refused;
            }
        }
        else if (request.Effort.Length > 0)
        {
            // The efforts depend on the model.
            sink.Activity(new("Effort", $"This model does not have the effort {request.Effort}, so the agent uses its own."));
        }

        foreach (var (option, value) in client.Options.ListAccessChanges(access))
        {
            if (await SetAsync(client, session, option, value, cancellationToken).ConfigureAwait(false) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>Changes a setting of the conversation.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="session">The conversation.</param>
    /// <param name="option">The setting.</param>
    /// <param name="value">The value.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or null when it is set.</returns>
    private static async Task<AcpError?> SetAsync(AcpClient client, string session, AcpOption option, string value, CancellationToken cancellationToken)
    {
        var error = await client.CallAsync(option.Method, (session, option, value), WriteChoice, cancellationToken).ConfigureAwait(false);
        if (error is null)
        {
            client.Options.Read(client.Result);
        }

        return error;
    }

    /// <summary>Recognises a refusal limited to the optional MCP parameters.</summary>
    /// <param name="error">The session opening result.</param>
    /// <param name="endpoint">The requested MCP address.</param>
    /// <returns>Whether the same session can be opened with mediation only.</returns>
    private static bool RejectsMcp(AcpError? error, string endpoint)
    {
        const int invalidParameters = -32_602;
        return endpoint.Length > 0 && error is { Code: invalidParameters } && error.Message.Contains("mcp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Chooses the supported session opening method.</summary>
    /// <param name="features">The provider capabilities.</param>
    /// <param name="previous">The requested session, cleared when continuation is unavailable.</param>
    /// <returns>The opening method.</returns>
    private static string SelectOpening(AcpFeatures features, ref string previous)
    {
        if (previous.Length > 0 && (features.CanResume || features.CanLoad))
        {
            return features.CanResume ? "session/resume" : "session/load";
        }

        previous = string.Empty;
        return "session/new";
    }

    /// <summary>Allows memory mediation only when no shared native servers would be lost.</summary>
    /// <param name="error">The opening error.</param>
    /// <param name="endpoint">The memory endpoint.</param>
    /// <param name="shared">The shared endpoints.</param>
    /// <returns>Whether a memory-only retry is safe.</returns>
    private static bool CanRetryMemory(AcpError? error, string endpoint, IReadOnlyDictionary<string, string>? shared) =>
        RejectsMcp(error, endpoint) && (shared is null || shared.Count == 0);

    /// <summary>Begins or continues a conversation.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="features">What the agent can do.</param>
    /// <param name="previous">The conversation to continue, or an empty string.</param>
    /// <param name="folder">The working folder.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <param name="endpoints">The ephemeral memory and shared endpoints, or empty for probing.</param>
    /// <param name="sink">Receives the effective memory transport after negotiation.</param>
    /// <returns>The conversation and the error, if there is one.</returns>
    private static async Task<(string Session, AcpError? Error)> OpenAsync(
        AcpClient client,
        AcpFeatures features,
        string previous,
        string folder,
        CancellationToken cancellationToken,
        (string? Memory, IReadOnlyDictionary<string, string>? Shared) endpoints = default,
        IRunSink? sink = null)
    {
        var method = SelectOpening(features, ref previous);
        var memoryEndpoint = endpoints.Memory ?? string.Empty;
        var sharedServers = endpoints.Shared;
        client.IsRepeating = previous.Length > 0;
        var nativeMemory = features.CanUseHttpMcp;
        if (!nativeMemory && sharedServers is { Count: > 0 })
        {
            return (string.Empty, new(0, "This agent does not support HTTP MCP servers required by the shared server configuration."));
        }

        var opening = (previous, folder, nativeMemory ? memoryEndpoint : string.Empty, sharedServers);
        var error = await client.CallAsync(method, opening, WriteOpening, cancellationToken).ConfigureAwait(false);
        if (features.CanUseHttpMcp && CanRetryMemory(error, memoryEndpoint, sharedServers))
        {
            // Retry only an explicit invalid MCP parameter before sending a prompt. Mediation remains available.
            error = await client.CallAsync(method, (previous, folder, string.Empty, sharedServers), WriteOpening, cancellationToken).ConfigureAwait(false);
            nativeMemory = false;
        }

        client.IsRepeating = false;
        if (error is not null)
        {
            return (string.Empty, error);
        }

        client.Options.Read(client.Result);
        ReportMemory(sink, memoryEndpoint, nativeMemory);

        return (previous.Length > 0 ? previous : client.Result["sessionId"u8].GetString(), null);
    }

    /// <summary>Publishes the effective transport after session negotiation.</summary>
    /// <param name="sink">Receives negotiated access.</param>
    /// <param name="endpoint">The requested scoped bridge.</param>
    /// <param name="native">Whether the agent accepted native HTTP.</param>
    private static void ReportMemory(IRunSink? sink, string endpoint, bool native)
    {
        if (endpoint.Length == 0 || sink is null)
        {
            return;
        }

        sink.Server(MemoryServer.Name, true);
        sink.Activity(new("Shared memory", native
            ? "Session uses the scoped HTTP bridge with mediated fallback."
            : "Session uses policy-controlled mediated memory; native HTTP MCP is unavailable."));
    }

    /// <summary>Writes the parameters that open a conversation.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The conversation to continue and the working folder.</param>
    private static void WriteOpening(
        Utf8JsonWriter writer,
        (string Previous, string Folder, string MemoryEndpoint, IReadOnlyDictionary<string, string>? SharedServers) state)
    {
        if (state.Previous.Length > 0)
        {
            writer.WriteString(SessionMember, state.Previous);
        }

        writer.WriteString("cwd", Path.GetFullPath(state.Folder));

        // The agent uses the servers from its own settings.
        writer.WriteStartArray("mcpServers");
        MemoryServer.WriteAcpServers(writer, state.MemoryEndpoint, state.SharedServers);
        writer.WriteEndArray();
    }

    /// <summary>Writes the parameters of a call that only needs the conversation.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="session">The conversation.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void WriteSession(Utf8JsonWriter writer, string session) => writer.WriteString(SessionMember, session);

    /// <summary>Writes a new value of a setting.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The conversation, the setting and the value.</param>
    private static void WriteChoice(Utf8JsonWriter writer, (string Session, AcpOption Option, string Value) state)
    {
        writer.WriteString(SessionMember, state.Session);
        switch (state.Option.Method)
        {
            case AcpOption.SetModel:
                {
                    writer.WriteString("modelId", state.Value);
                    break;
                }

            case AcpOption.SetMode:
                {
                    writer.WriteString("modeId", state.Value);
                    break;
                }

            default:
                {
                    writer.WriteString("configId", state.Option.Id);
                    writer.WriteString("value", state.Value);
                    break;
                }
        }
    }

    /// <summary>Writes the prompt.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The conversation, the run and its pictures.</param>
    private static void WritePrompt(Utf8JsonWriter writer, (string Session, RunRequest Request, List<(string MediaType, byte[] Content)> Images) state)
    {
        var instructions = state.Request.Instructions;
        writer.WriteString(SessionMember, state.Session);
        writer.WriteStartArray("prompt");
        writer.WriteStartObject();
        writer.WriteString(JsonNames.Type, "text");

        // ACP commands must start the first text block.
        var command = state.Request.ProviderCommand.Length > 0;
        writer.WriteString("text", instructions.Length > 0 && !command ? $"{instructions}\n\n{state.Request.Prompt}" : state.Request.Prompt);
        if (command && instructions.Length > 0)
        {
            writer.WriteEndObject();
            writer.WriteStartObject();
            writer.WriteString(JsonNames.Type, "text");
            writer.WriteString("text", instructions);
        }

        writer.WriteEndObject();
        foreach (var (mediaType, content) in state.Images)
        {
            writer.WriteStartObject();
            writer.WriteString(JsonNames.Type, "image");
            writer.WriteString("mimeType", mediaType);
            writer.WriteBase64String("data", content);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes the first call.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="isCopilot">Whether to ask for the errors that only Copilot reports.</param>
    private static void WriteGreeting(Utf8JsonWriter writer, bool isCopilot)
    {
        writer.WriteNumber("protocolVersion", ProtocolVersion);
        writer.WriteStartObject("clientCapabilities");
        writer.WriteStartObject("fs");
        writer.WriteBoolean("readTextFile", false);
        writer.WriteBoolean("writeTextFile", false);
        writer.WriteEndObject();
        writer.WriteBoolean("terminal", false);
        if (isCopilot)
        {
            writer.WriteStartObject("_meta");
            writer.WriteStartObject("github.com/copilot");
            writer.WriteStartArray("events");
            writer.WriteStringValue("session.error");
            writer.WriteStringValue("assistant.turn_start");
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteStartObject("clientInfo");
        writer.WriteString("name", "agentgrid");
        writer.WriteString("title", "AgentGrid");
        writer.WriteString("version", "1.0.0");
        writer.WriteEndObject();
    }

    /// <summary>Asks the agent what it can do.</summary>
    /// <param name="client">The connection.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The folder of the conversation.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The description of the agent.</returns>
    private async Task<AgentInstallation> ProbeAsync(AcpClient client, AgentSpec agent, string folder, CancellationToken cancellationToken)
    {
        var (features, error) = await GreetAsync(client, cancellationToken).ConfigureAwait(false);
        var session = string.Empty;
        if (error is null)
        {
            (session, error) = await OpenAsync(client, features, string.Empty, folder, cancellationToken).ConfigureAwait(false);
        }

        if (error is not null)
        {
            return new(agent.Id, Kind, agent.Name, features.Version, error.Describe(product.SignIn), [], default);
        }

        await client.WaitForSkillsAsync(CommandPatience, cancellationToken).ConfigureAwait(false);
        var models = client.Options.ListModels();
        if (features.CanDelete)
        {
            // The question for the models is no conversation the owner wants to find in the agent's list.
            _ = await client.CallAsync("session/delete", session, WriteSession, cancellationToken).ConfigureAwait(false);
        }

        return new(agent.Id, Kind, agent.Name, features.Version, string.Empty, models, default)
        {
            Commands = client.Commands,
            Skills = IsCopilot ? [] : client.Skills ?? [],
            Servers = await ReadServersAsync(agent, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>Continues or begins a conversation and sends the prompt.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="access">What it may do.</param>
    /// <param name="request">The run.</param>
    /// <param name="sink">Receives the output.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>How the run ended.</returns>
    private async Task<RunOutcome> RunAsync(AcpClient client, AcpAccess access, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        var (features, error) = await GreetAsync(client, cancellationToken).ConfigureAwait(false);
        var session = string.Empty;
        if (error is null)
        {
            var endpoints = (request.MemoryEndpoint, request.SharedServers);
            (session, error) = await OpenAsync(client, features, request.SessionId, request.WorkingDirectory, cancellationToken, endpoints, sink).ConfigureAwait(false);
        }

        error ??= await ConfigureAsync(client, access, session, request, sink, cancellationToken).ConfigureAwait(false);
        if (error is not null)
        {
            return error.End(product.SignIn);
        }

        sink.Session(session);
        sink.Started();
        var images = features.CanSeeImages ? await PromptImages.ReadAsync(request, cancellationToken).ConfigureAwait(false) : [];
        error = await client.CallAsync("session/prompt", (session, request, images), WritePrompt, cancellationToken).ConfigureAwait(false);
        return error is null ? Finish(client.Result, sink) : error.End(product.SignIn);
    }

    /// <summary>Starts the agent with what the product needs. An agent that was added by hand can have its own arguments.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The working folder.</param>
    /// <param name="usual">The arguments when the agent has none of its own.</param>
    /// <returns>The process.</returns>
    private AgentProcess Start(AgentSpec agent, string folder, IEnumerable<string> usual)
    {
        var variables = new Dictionary<string, string>();
        foreach (var (name, value) in product.Environment)
        {
            variables[name] = value;
        }

        foreach (var (name, value) in agent.Environment)
        {
            variables[name] = value;
        }

        var arguments = new List<string>(agent.Arguments.Length > 0 ? agent.Arguments : usual);
        if (product.HomeArgument.Length > 0 && agent.Environment.TryGetValue(product.HomeVariable, out var home))
        {
            arguments.Add(product.HomeArgument);
            arguments.Add(home);
        }

        return _start(agent with { Environment = variables }, folder, arguments);
    }

    /// <summary>Asks Copilot about itself.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="questions">The questions.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The answers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<CopilotAnswers> AskCopilotAsync(AgentSpec agent, ImmutableArray<(int Id, string Method)> questions, CancellationToken cancellationToken) =>
        new CopilotServer((spec, arguments) => Start(spec with { Arguments = [] }, Path.GetTempPath(), arguments), ServerPatience).AskAsync(agent, questions, cancellationToken);

    /// <summary>Reads the names of the MCP servers in the agent's settings.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The servers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<string[]> ReadServersAsync(AgentSpec agent, CancellationToken cancellationToken) => product.ServersFile.Length > 0
        ? ToolLists.ReadServersAsync(agent, product.HomeVariable, product.Home, product.ServersFile, cancellationToken)
        : Task.FromResult<string[]>([]);

    /// <summary>Checks a turn that Copilot has ended without an error, because it also does so when the account has no usage left.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="agent">How to start it.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>How the run ended.</returns>
    private async Task<RunOutcome> JudgeAsync(AcpClient client, AgentSpec agent, CancellationToken cancellationToken)
    {
        if (client.Failure is { IsLimit: false } problem)
        {
            return RunOutcome.Failure(problem.Message);
        }

        var message = client.Failure?.Message ?? client.LastError;
        if (message.Length == 0 || (client.Failure is null && UsageWords.Read(message) == AccountState.Unknown))
        {
            return RunOutcome.Success;
        }

        // Only the account knows when it has usage again. Without its word, an answer that only quotes an error stays an answer.
        var account = await CheckAccountAsync(agent, cancellationToken).ConfigureAwait(false);
        if (client.Failure is null && !account.IsEmpty)
        {
            return RunOutcome.Success;
        }

        return account.IsEmpty ? RunOutcome.NoUsage(message, account.State, account.ResetsAt) : RunOutcome.NoUsage(message, AccountState.UsedUpForNow, 0);
    }

    /// <summary>Greets the agent and uses its saved sign-in.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What the agent can do and the error, if there is one.</returns>
    private async Task<(AcpFeatures Features, AcpError? Error)> GreetAsync(AcpClient client, CancellationToken cancellationToken)
    {
        var error = await client.CallAsync("initialize", IsCopilot, WriteGreeting, cancellationToken).ConfigureAwait(false);
        var features = AcpFeatures.Read(client.Result);
        if (error is not null || product.SignInMethods.IsEmpty)
        {
            return (features, error);
        }

        foreach (var method in product.SignInMethods)
        {
            if (!features.SignInMethods.Contains(method))
            {
                continue;
            }

            error = await client.CallAsync("authenticate", method, static (writer, id) => writer.WriteString("methodId", id), cancellationToken).ConfigureAwait(false);
            return (features, error is null || error.IsLimit ? error : new(AcpError.SignInNeeded, error.Message));
        }

        return (features, new(AcpError.SignInNeeded, "The agent has no saved sign-in."));
    }
}
