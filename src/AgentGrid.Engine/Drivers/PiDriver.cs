// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs the Pi coding agent.</summary>
/// <param name="start">Starts the agent in a folder, or null to start it as a program.</param>
internal sealed class PiDriver(Func<AgentSpec, string, IEnumerable<string>, AgentProcess>? start = null) : IAgentDriver
{
    /// <summary>What to do when Pi has no models.</summary>
    private const string SignInHint = "Pi has no models yet. Sign in on this node first. Open a terminal there and run: pi auth login";

    /// <summary>The arguments that every use of Pi needs.</summary>
    private static readonly string[] _serving = ["--mode", "rpc"];

    /// <summary>Starts an agent.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Pi;

    /// <inheritdoc/>
    public string CommandName => "pi";

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        await using var process = _start(agent, Path.GetTempPath(), [.. _serving, "--no-session", "--no-approve"]);
        var client = new PiClient(process, null);
        string[] efforts = [];
        if ((await client.CallAsync("get_available_thinking_levels", cancellationToken).ConfigureAwait(false)).Length == 0)
        {
            efforts = JsonLists.ReadStrings(client.Data["levels"u8]);
        }

        SkillInfo[] skills = [];
        if ((await client.CallAsync("get_commands", cancellationToken).ConfigureAwait(false)).Length == 0)
        {
            skills = ToolLists.ReadSkills(client.Data["commands"u8]);
        }

        var problem = await client.CallAsync("get_available_models", cancellationToken).ConfigureAwait(false);
        var models = problem.Length == 0 ? ReadModels(client.Data["models"u8], efforts) : [];
        problem = problem.Length == 0 && models.Length == 0 ? SignInHint : problem;
        return new(agent.Id, Kind, agent.Name, string.Empty, problem, models, default) { Skills = skills };
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        if (CreateArguments(request) is not { } arguments)
        {
            return RunOutcome.Failure("Pi cannot ask before it acts. Give this node full access, or let it only read.");
        }

        await using var process = _start(agent, request.WorkingDirectory, arguments);
        var client = new PiClient(process, sink);
        try
        {
            var problem = await RunAsync(client, request, sink, cancellationToken).ConfigureAwait(false);
            return problem.Length == 0 ? RunOutcome.Success : new AcpError(0, problem).End(string.Empty);
        }
        catch (IOException exception)
        {
            return RunOutcome.Failure(exception.Message);
        }
    }

    /// <summary>Chooses the arguments for a run.</summary>
    /// <param name="request">The run.</param>
    /// <returns>The arguments, or null when Pi cannot keep to the access of the run.</returns>
    internal static List<string>? CreateArguments(RunRequest request)
    {
        List<string> arguments = [.. _serving];
        if (request.SessionId.Length > 0)
        {
            arguments.Add("--session");
            arguments.Add(request.SessionId);
        }

        switch (request.Permission)
        {
            case PermissionLevel.Full:
                {
                    return arguments;
                }

            case PermissionLevel.ReadOnly:
                {
                    arguments.AddRange(["--tools", "read,grep,find,ls", "--no-mcp", "--no-approve"]);
                    return arguments;
                }

            default:
                {
                    return null;
                }
        }
    }

    /// <summary>Prepares the conversation, sends the prompt and waits for the end.</summary>
    /// <param name="client">The agent.</param>
    /// <param name="request">The run.</param>
    /// <param name="sink">Receives the output.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The problem, or an empty string when the task is done.</returns>
    private static async Task<string> RunAsync(PiClient client, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        var problem = await client.CallAsync("get_state", cancellationToken).ConfigureAwait(false);
        if (problem.Length > 0)
        {
            return problem;
        }

        sink.Session(client.Data[JsonNames.SessionId].GetString());
        if (request.Model.Length > 0)
        {
            problem = await client.CallAsync("set_model", request.Model, WriteModel, cancellationToken).ConfigureAwait(false);
        }

        if (problem.Length == 0 && request.Effort.Length > 0)
        {
            problem = await client.CallAsync("set_thinking_level", request.Effort, static (writer, level) => writer.WriteString("level", level), cancellationToken).ConfigureAwait(false);
        }

        if (problem.Length > 0)
        {
            return problem;
        }

        sink.Started();
        var images = await PromptImages.ReadAsync(request, cancellationToken).ConfigureAwait(false);
        problem = await client.CallAsync("prompt", (request, images), WritePrompt, cancellationToken).ConfigureAwait(false);
        return problem.Length > 0 || client.Data["disposition"u8].Is("handled"u8)
            ? problem
            : await client.FinishAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the models.</summary>
    /// <param name="list">The list.</param>
    /// <param name="efforts">The levels of the model in use.</param>
    /// <returns>The models.</returns>
    private static ModelInfo[] ReadModels(JsonCursor list, string[] efforts)
    {
        var models = new List<ModelInfo>();
        while (list.MoveNext(out var model))
        {
            var id = $"{model["provider"u8].GetString()}/{model[JsonNames.Id].GetString()}";
            var canThink = model["reasoning"u8].Token == JsonTokenType.True;
            models.Add(new(id, model["name"u8].GetString(), string.Empty, IsDefault: false, canThink ? efforts : []));
        }

        return [.. models];
    }

    /// <summary>Writes the choice of a model.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="model">The provider and the model.</param>
    private static void WriteModel(Utf8JsonWriter writer, string model)
    {
        var split = model.IndexOf('/', StringComparison.Ordinal);
        writer.WriteString("provider", split > 0 ? model.AsSpan(0, split) : []);
        writer.WriteString("modelId", model.AsSpan(split + 1));
    }

    /// <summary>Writes the prompt.</summary>
    /// <param name="writer">The target.</param>
    /// <param name="state">The run and its pictures.</param>
    private static void WritePrompt(Utf8JsonWriter writer, (RunRequest Request, List<(string MediaType, byte[] Content)> Images) state)
    {
        var instructions = state.Request.Instructions;
        writer.WriteString("message", instructions.Length > 0 ? $"{instructions}\n\n{state.Request.Prompt}" : state.Request.Prompt);
        writer.WriteStartArray("images");
        foreach (var (mediaType, content) in state.Images)
        {
            writer.WriteStartObject();
            writer.WriteString(JsonNames.Type, "image");
            writer.WriteBase64String("data", content);
            writer.WriteString("mimeType", mediaType);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }
}
