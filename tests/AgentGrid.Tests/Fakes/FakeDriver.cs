// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Plays an agent. As an orchestrator it hands out the plan in the task and then repeats the results.</summary>
internal sealed class FakeDriver : IAgentDriver
{
    /// <summary>The prompt that makes the agent ask for approval.</summary>
    public const string AskPrompt = "ask";

    /// <summary>The prompt that makes the agent want to know something.</summary>
    public const string KnowPrompt = "know";

    /// <summary>The prompt that makes the agent work until it is stopped.</summary>
    public const string WaitPrompt = "wait";

    /// <summary>The model the agent offers.</summary>
    public const string Model = "fake-model";

    /// <summary>Starts the plan in a task.</summary>
    public const string PlanMark = "PLAN ";

    /// <summary>The start of a prompt that makes the agent write a file: the name follows, then the content.</summary>
    public const string WriteMark = "WRITE ";

    /// <summary>The start of a prompt that makes the agent answer with a file.</summary>
    public const string ReadMark = "READ ";

    /// <summary>Gives each new native conversation its own identity.</summary>
    private int _sessions;

    /// <summary>Gets what the agent wants to know.</summary>
    public static AgentQuestion[] Questions { get; } =
    [
        new("Color", "Which color?", IsMultiple: false, [new("Red", "It is warm."), new("Blue", string.Empty)]),
        new("Sizes", "Which sizes?", IsMultiple: true, [new("Small", string.Empty), new("Large", string.Empty)]),
        new(string.Empty, "What is its name?", IsMultiple: false, []),
    ];

    /// <summary>Gets or sets the provider identity exercised by the common run pipeline.</summary>
    public AgentKind Kind { get; set; } = AgentKind.Claude;

    /// <summary>Gets or sets a value indicating whether this scripted provider uses the cloud route.</summary>
    public bool IsCloud { get; set; }

    /// <summary>Gets or sets the actual turn implementation when only discovery is simulated.</summary>
    public IAgentDriver? TurnDriver { get; set; }

    /// <inheritdoc/>
    public string CommandName => "agentgrid-agent-that-is-not-installed";

    /// <summary>Gets whether a provider turn received a device grant. No credentials are retained.</summary>
    public bool ReceivedDeviceGrant { get; private set; }

    /// <summary>Gets the requests the agent received.</summary>
    public ConcurrentQueue<RunRequest> Requests { get; } = [];

    /// <summary>Gets the task IDs of blocked provider turns that observed cancellation.</summary>
    public ConcurrentQueue<Guid> CancelledTurns { get; } = [];

    /// <summary>Gets or sets additional progress from the scripted provider.</summary>
    public Action<IRunSink>? Progress { get; set; }

    /// <summary>Gets or sets a test response that depends on the current provider turn.</summary>
    public Func<RunRequest, string?>? Respond { get; set; }

    /// <summary>Gets or sets an optional cumulative provider usage report for each attempt.</summary>
    public RunUsage? UsageReport { get; set; }

    /// <summary>Gets or sets a value indicating whether every turn hangs until it is stopped.</summary>
    public bool IsStuck { get; set; }

    /// <summary>Gets the answers of the next turns. Without any, the prompt decides.</summary>
    public ConcurrentQueue<string> Answers { get; } = [];

    /// <summary>Gets the skills to publish.</summary>
    public List<SkillInfo> Skills { get; } = [];

    /// <summary>Gets the model catalog published by this installation.</summary>
    public List<ModelInfo> Models { get; } = [new(Model, Model, string.Empty, IsDefault: true, ["low"])];

    /// <summary>Gets or sets how every turn fails.</summary>
    public RunFailure Failure { get; set; }

    /// <summary>Gets or sets what is wrong with the account when a turn fails.</summary>
    public AccountState Account { get; set; }

    /// <summary>Gets or sets what the agent waits for before it writes a file.</summary>
    public Func<Task> BeforeWrite { get; set; } = static () => Task.CompletedTask;

    /// <summary>Gets a value indicating whether the agent was asked to write a file.</summary>
    public bool WasAskedToWrite => Array.Exists(Requests.ToArray(), static request => request.Prompt.StartsWith(WriteMark, StringComparison.Ordinal));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken) =>
        Task.FromResult(new AgentInstallation(agent.Id, agent.Kind, agent.Name, "1.0", string.Empty, [.. Models], default)
        { Skills = [.. Skills], Commands = [.. Skills] });

    /// <inheritdoc/>
    public Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        // Snapshot the behavior before publishing the request so a test can change it for the next turn.
        var isStuck = IsStuck;
        ReceivedDeviceGrant |= agent.Environment.ContainsKey("AGENTGRID_TEST_DEVICE");
        Requests.Enqueue(request);
        return TurnDriver?.RunAsync(agent, request, sink, cancellationToken) ?? SimulateAsync(request, sink, isStuck, cancellationToken);
    }

    /// <summary>Creates the answer to a prompt.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The answer.</returns>
    private static string Answer(RunRequest request)
    {
        var prompt = request.Prompt;
        var line = prompt.AsSpan(0, prompt.AsSpan().IndexOfAny('\r', '\n') is > 0 and var end ? end : prompt.Length);
        if (line.StartsWith(WriteMark))
        {
            var command = line[WriteMark.Length..];
            var space = command.IndexOf(' ');
            File.WriteAllText(Path.Combine(request.WorkingDirectory, command[..space].ToString()), $"{command[(space + 1)..]}\n");
            return "written";
        }

        if (line.StartsWith(ReadMark))
        {
            return File.ReadAllText(Path.Combine(request.WorkingDirectory, line[ReadMark.Length..].ToString()));
        }

        if (prompt.Contains("# Result of", StringComparison.Ordinal) || prompt.Contains("# FAILED of", StringComparison.Ordinal))
        {
            return $"FINAL {prompt}";
        }

        var plan = prompt.IndexOf(PlanMark, StringComparison.Ordinal);
        return plan < 0 ? prompt : $"I will share this.\n```agentgrid\n{prompt[(plan + PlanMark.Length)..prompt.IndexOf('\n', plan)]}\n```";
    }

    /// <summary>Matches a scripted command with or without appended project instructions.</summary>
    /// <param name="prompt">Full provider prompt.</param>
    /// <param name="command">Expected first line.</param>
    /// <returns>Whether the driver should run the command.</returns>
    private static bool Matches(string prompt, string command) => prompt == command || prompt.StartsWith(command + Environment.NewLine, StringComparison.Ordinal);

    /// <summary>Emits the scripted events for one provider turn.</summary>
    /// <param name="request">Provider request.</param>
    /// <param name="sink">Run event destination.</param>
    /// <param name="isStuck">Whether to await cancellation.</param>
    /// <param name="cancellationToken">Run lifetime.</param>
    /// <returns>Simulated outcome.</returns>
    private async Task<RunOutcome> SimulateAsync(RunRequest request, IRunSink sink, bool isStuck, CancellationToken cancellationToken)
    {
        sink.Started();
        sink.Session(SessionFor(request));
        ReportUsage(sink);
        if (Failure != RunFailure.None)
        {
            return new(Failure, "It failed.", 0) { Account = Account };
        }

        if (isStuck || request.Prompt == WaitPrompt)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                CancelledTurns.Enqueue(request.TaskId);
                throw;
            }
        }

        if (NextAnswer(request) is { } next)
        {
            sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(next));
            return RunOutcome.Success;
        }

        if (Matches(request.Prompt, AskPrompt))
        {
            var allowed = await sink.ApproveAsync(new("Write", "file.txt"), cancellationToken).ConfigureAwait(false);
            sink.Text(OutputChannel.Answer, allowed ? "allowed"u8 : "denied"u8);
            return RunOutcome.Success;
        }

        if (Matches(request.Prompt, KnowPrompt))
        {
            var answer = await sink.AskAsync(new(new("Question", "Which color?"), Questions) { IsClarification = true }, cancellationToken).ConfigureAwait(false);
            sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(answer.IsAllowed ? string.Join(';', answer.Texts) : "no answer"));
            return RunOutcome.Success;
        }

        if (request.Prompt.StartsWith(WriteMark, StringComparison.Ordinal))
        {
            await BeforeWrite().WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(Answer(request)));
        return RunOutcome.Success;
    }

    /// <summary>Emits an optional provider report for this physical attempt.</summary>
    /// <param name="sink">The run events.</param>
    private void ReportUsage(IRunSink sink)
    {
        Progress?.Invoke(sink);
        if (UsageReport is not { } usage)
        {
            return;
        }

        sink.Usage(usage);
    }

    /// <summary>Supplies a scripted answer, optionally using the current turn.</summary>
    /// <param name="request">The current run.</param>
    /// <returns>The next scripted answer, if any.</returns>
    private string? NextAnswer(RunRequest request) => Respond?.Invoke(request) ?? (Answers.TryDequeue(out var answer) ? answer : null);

    /// <summary>Preserves the provider identity on a resumed turn.</summary>
    /// <param name="request">Start request.</param>
    /// <returns>A stable session.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private string SessionFor(RunRequest request) => request.SessionId.Length == 0 ? $"session-{Interlocked.Increment(ref _sessions)}" : request.SessionId;
}
