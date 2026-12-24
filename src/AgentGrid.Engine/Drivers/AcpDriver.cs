// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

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

    /// <summary>Starts an agent.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <inheritdoc/>
    public AgentKind Kind => product.Kind;

    /// <inheritdoc/>
    public string CommandName => product.Command;

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var folder = Path.GetTempPath();
        await using var process = Start(agent, folder);
        try
        {
            return await ProbeAsync(new(process, new(PermissionLevel.ReadOnly, folder), null), agent, folder, cancellationToken).ConfigureAwait(false);
        }
        catch (AuthenticationException exception)
        {
            var problem = new AcpError(AcpError.SignInNeeded, exception.Message).Describe(product.SignIn);
            return new(agent.Id, Kind, agent.Name, string.Empty, problem, [], default);
        }
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        await using var process = Start(agent, request.WorkingDirectory);
        var access = new AcpAccess(request.Permission, request.WorkingDirectory);
        var client = new AcpClient(process, access, sink);
        try
        {
            return await RunAsync(client, access, request, sink, cancellationToken).ConfigureAwait(false);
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
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The error, or null when everything is set.</returns>
    private static async Task<AcpError?> ConfigureAsync(AcpClient client, AcpAccess access, string session, RunRequest request, CancellationToken cancellationToken)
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

        // The efforts depend on the model. One that the model does not have is left out.
        if (client.Options.Effort is { } effort && effort.Has(request.Effort) && await SetAsync(client, session, effort, request.Effort, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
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

    /// <summary>Begins or continues a conversation.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="features">What the agent can do.</param>
    /// <param name="previous">The conversation to continue, or an empty string.</param>
    /// <param name="folder">The working folder.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The conversation and the error, if there is one.</returns>
    private static async Task<(string Session, AcpError? Error)> OpenAsync(AcpClient client, AcpFeatures features, string previous, string folder, CancellationToken cancellationToken)
    {
        var method = "session/new";
        if (previous.Length > 0 && (features.CanResume || features.CanLoad))
        {
            method = features.CanResume ? "session/resume" : "session/load";
        }
        else
        {
            previous = string.Empty;
        }

        client.IsRepeating = previous.Length > 0;
        var error = await client.CallAsync(method, (previous, folder), WriteOpening, cancellationToken).ConfigureAwait(false);
        client.IsRepeating = false;
        if (error is not null)
        {
            return (string.Empty, error);
        }

        client.Options.Read(client.Result);
        return (previous.Length > 0 ? previous : client.Result["sessionId"u8].GetString(), null);
    }

    /// <summary>Writes the parameters that open a conversation.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The conversation to continue and the working folder.</param>
    private static void WriteOpening(Utf8JsonWriter writer, (string Previous, string Folder) state)
    {
        if (state.Previous.Length > 0)
        {
            writer.WriteString(SessionMember, state.Previous);
        }

        writer.WriteString("cwd", Path.GetFullPath(state.Folder));

        // The agent uses the servers from its own settings.
        writer.WriteStartArray("mcpServers");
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

        // The protocol has no place for instructions, so they come first in the prompt.
        writer.WriteString("text", instructions.Length > 0 ? $"{instructions}\n\n{state.Request.Prompt}" : state.Request.Prompt);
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
    /// <param name="version">The version of the protocol.</param>
    private static void WriteGreeting(Utf8JsonWriter writer, int version)
    {
        writer.WriteNumber("protocolVersion", version);
        writer.WriteStartObject("clientCapabilities");
        writer.WriteStartObject("fs");
        writer.WriteBoolean("readTextFile", false);
        writer.WriteBoolean("writeTextFile", false);
        writer.WriteEndObject();
        writer.WriteBoolean("terminal", false);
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

        await client.WaitForSkillsAsync(SkillPatience, cancellationToken).ConfigureAwait(false);
        var models = client.Options.ListModels();
        if (features.CanDelete)
        {
            // The question for the models is no conversation the owner wants to find in the agent's list.
            _ = await client.CallAsync("session/delete", session, WriteSession, cancellationToken).ConfigureAwait(false);
        }

        return new(agent.Id, Kind, agent.Name, features.Version, string.Empty, models, default)
        {
            Skills = client.Skills ?? [],
            Servers = product.ServersFile.Length > 0
                ? await ToolLists.ReadServersAsync(agent, product.HomeVariable, product.Home, product.ServersFile, cancellationToken).ConfigureAwait(false)
                : [],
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
            (session, error) = await OpenAsync(client, features, request.SessionId, request.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        }

        error ??= await ConfigureAsync(client, access, session, request, cancellationToken).ConfigureAwait(false);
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
    /// <returns>The process.</returns>
    private AgentProcess Start(AgentSpec agent, string folder)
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

        var arguments = new List<string>(agent.Arguments.Length > 0 ? agent.Arguments : product.Arguments);
        if (product.HomeArgument.Length > 0 && agent.Environment.TryGetValue(product.HomeVariable, out var home))
        {
            arguments.Add(product.HomeArgument);
            arguments.Add(home);
        }

        return _start(agent with { Environment = variables }, folder, arguments);
    }

    /// <summary>Greets the agent and uses its saved sign-in.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What the agent can do and the error, if there is one.</returns>
    private async Task<(AcpFeatures Features, AcpError? Error)> GreetAsync(AcpClient client, CancellationToken cancellationToken)
    {
        var error = await client.CallAsync("initialize", ProtocolVersion, WriteGreeting, cancellationToken).ConfigureAwait(false);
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
