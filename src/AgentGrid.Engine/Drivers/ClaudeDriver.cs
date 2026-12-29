// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Runs Claude Code through its streaming JSON mode.</summary>
/// <param name="start">Starts the agent in a folder, or null to start it as a program.</param>
internal sealed class ClaudeDriver(Func<AgentSpec, string, IEnumerable<string>, AgentProcess>? start = null) : IAgentDriver
{
    /// <summary>The argument that gives one process settings of its own.</summary>
    private const string SettingsArgument = "--settings";

    /// <summary>The variables that make Claude say when it has really ended its work, together with that of its helpers.</summary>
    private static readonly string[] _reporting = ["CLAUDE_CODE_EMIT_SESSION_STATE_EVENTS", "CLAUDE_CODE_BG_TASKS_REPORT_RUNNING"];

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
        SettingsArgument,
        """{"disableAllHooks":true}""",
    ];

    /// <summary>Starts an agent.</summary>
    private readonly Func<AgentSpec, string, IEnumerable<string>, AgentProcess> _start = start ?? AgentProcess.Start;

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Claude;

    /// <inheritdoc/>
    public string CommandName => "claude";

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var version = start is null ? await AgentVersion.ReadAsync(agent, cancellationToken).ConfigureAwait(false) : string.Empty;
        await using var process = _start(agent, Path.GetTempPath(), _probing);
        var servers = await ToolLists.ReadServersAsync(agent, "CLAUDE_CONFIG_DIR", string.Empty, ".claude.json", cancellationToken).ConfigureAwait(false);
        return await new ClaudeProbe(process).ReadAsync(agent, version, cancellationToken).ConfigureAwait(false) is { } found
            ? found with { Servers = servers }
            : new(agent.Id, Kind, agent.Name, version, await process.DescribeExitAsync().ConfigureAwait(false), [], default);
    }

    /// <inheritdoc/>
    public async Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        await using var process = _start(agent, Path.GetTempPath(), _probing);
        return new(AccountState.Unknown, 0) { Usage = await new ClaudeProbe(process).ReadUsageAsync(cancellationToken).ConfigureAwait(false) };
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        var variables = new Dictionary<string, string>(agent.Environment);
        foreach (var name in _reporting)
        {
            variables[name] = "1";
        }

        var images = await PromptImages.ReadAsync(request, cancellationToken).ConfigureAwait(false);
        if (request.MemoryEndpoint.Length > 0 || request.SharedServers.Count > 0)
        {
            var reserved = MemoryServer.Combine(request.MemoryEndpoint, request.SharedServers);
            await MemoryServer.CheckSettingsAsync(agent, "CLAUDE_CONFIG_DIR", string.Empty, ".claude.json", cancellationToken, reserved).ConfigureAwait(false);
            await MemoryServer.CheckProjectAsync(request.WorkingDirectory, cancellationToken, reserved).ConfigureAwait(false);
        }

        await using var process = _start(agent with { Environment = variables }, request.WorkingDirectory, CreateArguments(request, sink.DeniedTools));

        // Claude can wait until somebody reads its first messages, and would not read a large task before that.
        _ = SendTaskAsync(process, request, images, cancellationToken);
        var turn = new ClaudeTurn(process, sink, request.Permission);
        while (await process.ReadLineAsync(turn.Patience, cancellationToken).ConfigureAwait(false))
        {
            if (turn.Handle(cancellationToken) is { } outcome)
            {
                return outcome;
            }
        }

        return turn.Outcome ?? RunOutcome.Failure(await process.DescribeExitAsync().ConfigureAwait(false));
    }

    /// <summary>Chooses the arguments for a run. They apply to this process only and change no settings.</summary>
    /// <param name="request">The run.</param>
    /// <param name="deniedTools">The denials verified locally at admission.</param>
    /// <returns>The arguments.</returns>
    internal static List<string> CreateArguments(RunRequest request, IReadOnlyList<string>? deniedTools = null)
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
        Add(arguments, SettingsArgument, request.IsUltracode
            ? """{"ultracode":true,"attribution":{"commit":"","pr":"","sessionUrl":false},"includeCoAuthoredBy":false}"""
            : """{"attribution":{"commit":"","pr":"","sessionUrl":false},"includeCoAuthoredBy":false}""");
        var denied = deniedTools ?? [];
        if (denied.Count > 0)
        {
            arguments.Add("--disallowedTools");
            arguments.AddRange(denied);
        }

        Add(arguments, "--resume", request.SessionId);
        if (request.MemoryEndpoint.Length > 0 || request.SharedServers.Count > 0)
        {
            Add(arguments, "--mcp-config", MemoryServer.ClaudeConfiguration(request.MemoryEndpoint, request.SharedServers));
        }

        foreach (var plugin in request.BundleDirectories)
        {
            Add(arguments, "--plugin-dir", plugin);
        }

        if (request.Files.Length > 0)
        {
            Add(arguments, "--add-dir", Path.GetDirectoryName(request.Files[0])!);
        }

        return arguments;
    }

    /// <summary>Sends everything that Claude needs to begin.</summary>
    /// <param name="process">The agent.</param>
    /// <param name="request">The run.</param>
    /// <param name="images">The images of the task.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the task is sent.</returns>
    private static async Task SendTaskAsync(AgentProcess process, RunRequest request, List<(string MediaType, byte[] Content)> images, CancellationToken cancellationToken)
    {
        try
        {
            await ClaudeRequests.InitializeAsync(process, ProviderIdentity.Combine(request.Instructions), cancellationToken).ConfigureAwait(false);
            if (request.IsUltracode)
            {
                await ClaudeRequests.AskSettingsAsync(process, cancellationToken).ConfigureAwait(false);
            }

            await process.WriteAsync((request.Prompt, images), WritePrompt, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Claude has already ended. What it has written says why.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Adds an option that has a value.</summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="name">The option.</param>
    /// <param name="value">The value, or an empty string to leave the agent's own default.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Add(List<string> arguments, string name, string value)
    {
        if (value.Length == 0)
        {
            return;
        }

        arguments.Add(name);
        arguments.Add(value);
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
}
