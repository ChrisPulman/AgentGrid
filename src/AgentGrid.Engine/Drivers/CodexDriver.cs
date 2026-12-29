// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs Codex through its app server.</summary>
/// <param name="start">Starts the agent in a folder, or null to start it as a program.</param>
/// <param name="helperPatience">How long helpers may be silent after the end of the turn, or null for the usual time.</param>
internal sealed class CodexDriver(Func<AgentSpec, string, IEnumerable<string>, AgentProcess>? start = null, TimeSpan? helperPatience = null) : IAgentDriver
{
    /// <summary>The identifier of the greeting.</summary>
    private const int InitializeId = 1;

    /// <summary>The identifier of the request that starts the turn.</summary>
    private const int TurnId = 3;

    /// <summary>How long helpers may usually be silent after the end of the turn before they are stopped.</summary>
    private static readonly TimeSpan HelperPatience = TimeSpan.FromMinutes(10);

    /// <summary>The arguments that start the app server.</summary>
    private static readonly string[] _arguments = ["app-server"];

    /// <summary>Starts an agent.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Codex;

    /// <inheritdoc/>
    public string CommandName => "codex";

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var version = await AgentVersion.ReadAsync(agent, cancellationToken).ConfigureAwait(false);
        await using var process = _start(agent, Path.GetTempPath(), _arguments);
        await InitializeAsync(process, cancellationToken).ConfigureAwait(false);
        var probe = new CodexProbe(process);
        return await probe.AskAsync(CodexProbe.AllQuestions, cancellationToken).ConfigureAwait(false)
            ? probe.Describe(agent, version)
            : new(agent.Id, Kind, agent.Name, version, await process.DescribeExitAsync().ConfigureAwait(false), [], default);
    }

    /// <inheritdoc/>
    public async Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        await using var process = _start(agent, Path.GetTempPath(), _arguments);
        await InitializeAsync(process, cancellationToken).ConfigureAwait(false);
        var probe = new CodexProbe(process);
        return await probe.AskAsync(CodexProbe.AccountQuestions, cancellationToken).ConfigureAwait(false) ? probe.Account : default;
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        await using var process = _start(agent, request.WorkingDirectory, _arguments);
        await InitializeAsync(process, cancellationToken).ConfigureAwait(false);
        if (!await CheckMemoryServerAsync(process, request, cancellationToken).ConfigureAwait(false))
        {
            return RunOutcome.Failure("Could not check the agent's MCP server names.");
        }

        if (await SettleAsync(process, request, cancellationToken).ConfigureAwait(false) is not { } settled)
        {
            return RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
        }

        return await ResolveSkillAsync(process, settled, cancellationToken).ConfigureAwait(false) is { } path
            ? await RunTurnAsync(process, settled, sink, path, cancellationToken).ConfigureAwait(false)
            : RunOutcome.Failure("Codex could not resolve one enabled skill with that name in this workspace.");
    }

    /// <summary>Looks up a selected skill on the provider host before opening a thread.</summary>
    /// <param name="process">Provider connection.</param>
    /// <param name="request">Selected command and workspace.</param>
    /// <param name="token">Stops the operation.</param>
    /// <returns>The path, empty for plain text or null when the skill is unavailable.</returns>
    private static async Task<string?> ResolveSkillAsync(AgentProcess process, RunRequest request, CancellationToken token)
    {
        if (request.ProviderCommand.Length == 0 || request.ProviderCommand == CodexCompaction.Name)
        {
            return string.Empty;
        }

        var probe = new CodexProbe(process, Path.GetFullPath(request.WorkingDirectory)) { RequestedSkill = request.ProviderCommand };
        return await probe.AskAsync(CodexProbe.SkillQuestions, token).ConfigureAwait(false) && probe.SkillPath.Length > 0
            ? probe.SkillPath
            : null;
    }

    /// <summary>Checks whether the reserved memory server name is available for this run.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>Whether the check completed.</returns>
    private static async Task<bool> CheckMemoryServerAsync(AgentProcess process, RunRequest request, CancellationToken cancellationToken)
    {
        if (request.MemoryEndpoint.Length == 0 && request.SharedServers.Count == 0)
        {
            return true;
        }

        var probe = new CodexProbe(process, Path.GetFullPath(request.WorkingDirectory));
        if (!await probe.AskAsync(CodexProbe.ModelQuestions, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        MemoryServer.EnsureAvailable(probe.ConfiguredServers, MemoryServer.Combine(request.MemoryEndpoint, request.SharedServers));
        return true;
    }

    /// <summary>Fills in the agent's own model and effort for a conversation that goes on. Codex would keep those of the last turn, which the user may have changed back since.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The run with its model and effort, or <see langword="null"/> when the agent has stopped.</returns>
    private static async Task<RunRequest?> SettleAsync(AgentProcess process, RunRequest request, CancellationToken cancellationToken)
    {
        if (request.SessionId.Length == 0 || (request.Model.Length > 0 && request.Effort.Length > 0))
        {
            return request;
        }

        var probe = new CodexProbe(process, Path.GetFullPath(request.WorkingDirectory));
        if (!await probe.AskAsync(CodexProbe.ModelQuestions, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var (model, effort) = probe.Settle(request.Model);
        return request with { Model = model, Effort = request.Effort.Length > 0 ? request.Effort : effort };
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

    /// <summary>Writes the request that opens a conversation. Its settings apply to this conversation only.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="request">The run.</param>
    private static void WriteThread(Utf8JsonWriter writer, RunRequest request)
    {
        writer.WriteNumber(JsonNames.Id, CodexTurn.ThreadId);
        writer.WriteString(JsonNames.Method, request.SessionId.Length > 0 ? "thread/resume" : "thread/start");
        writer.WriteStartObject(JsonNames.Params);
        Write(writer, "threadId", request.SessionId);
        if (request.SessionId.Length > 0)
        {
            // The old messages are not shown, so they need not be sent.
            writer.WriteBoolean("excludeTurns", true);
        }

        Write(writer, "model", request.Model);
        Write(writer, "developerInstructions", ProviderIdentity.Combine(request.Instructions));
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
        MemoryServer.WriteCodexConfiguration(writer, request.MemoryEndpoint, request.SharedServers);
        writer.WriteEndObject();
    }

    /// <summary>Writes the request that starts the turn.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="state">The conversation and the run.</param>
    private static void WriteTurn(Utf8JsonWriter writer, (string Thread, RunRequest Request, string Path) state)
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
        if (state.Path.Length > 0)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "skill");
            writer.WriteString("name", state.Request.ProviderCommand);
            writer.WriteString("path", state.Path);
            writer.WriteEndObject();
        }

        for (var index = 0; index < state.Request.Files.Length; index++)
        {
            if (!state.Request.Attachments[index].IsImage)
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteString("type", "localImage");
            writer.WriteString("path", state.Request.Files[index]);
            writer.WriteEndObject();
        }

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

    /// <summary>Runs one resolved turn.</summary>
    /// <param name="process">The agent connection.</param>
    /// <param name="settled">Resolved request.</param>
    /// <param name="sink">Progress receiver.</param>
    /// <param name="path">Optional provider-resolved skill.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The outcome.</returns>
    private async Task<RunOutcome> RunTurnAsync(AgentProcess process, RunRequest settled, IRunSink sink, string path, CancellationToken cancellationToken)
    {
        await process.WriteAsync(settled, WriteThread, cancellationToken).ConfigureAwait(false);
        var turn = new CodexTurn(process, sink, settled.Permission, helperPatience ?? HelperPatience);
        while (await process.ReadLineAsync(turn.Patience, cancellationToken).ConfigureAwait(false))
        {
            if (!process.IsMessage)
            {
                continue;
            }

            var wasOpen = turn.Thread.Length > 0;
            if (turn.Handle(cancellationToken) is { } outcome)
            {
                return outcome;
            }

            if (wasOpen || turn.Thread.Length == 0)
            {
                continue;
            }

            if (settled.ProviderCommand == CodexCompaction.Name)
            {
                return await CodexCompaction.RunAsync(process, settled, turn.Thread, sink, cancellationToken).ConfigureAwait(false);
            }

            sink.Session(turn.Thread);
            await process.WriteAsync((turn.Thread, settled, path), WriteTurn, cancellationToken).ConfigureAwait(false);
            sink.Started();
        }

        return turn.Outcome ?? RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
    }
}
