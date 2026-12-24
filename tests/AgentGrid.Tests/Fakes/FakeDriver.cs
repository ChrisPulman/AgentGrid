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

    /// <summary>The prompt that makes the agent work until it is stopped.</summary>
    public const string WaitPrompt = "wait";

    /// <summary>The model the agent offers.</summary>
    public const string Model = "fake-model";

    /// <summary>Starts the plan in a task.</summary>
    public const string PlanMark = "PLAN ";

    /// <inheritdoc/>
    public AgentKind Kind => AgentKind.Claude;

    /// <inheritdoc/>
    public string CommandName => "agentgrid-agent-that-is-not-installed";

    /// <summary>Gets the requests the agent received.</summary>
    public ConcurrentQueue<RunRequest> Requests { get; } = [];

    /// <summary>Gets or sets a value indicating whether every turn hangs until it is stopped.</summary>
    public bool IsStuck { get; set; }

    /// <summary>Gets or sets how every turn fails.</summary>
    public RunFailure Failure { get; set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken) =>
        Task.FromResult(new AgentInstallation(agent.Id, agent.Kind, agent.Name, "1.0", string.Empty, [new(Model, Model, string.Empty, IsDefault: true, ["low"])], default));

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        sink.Started();
        sink.Session("session-1");
        if (Failure != RunFailure.None)
        {
            return new(Failure, "It failed.", 0);
        }

        if (IsStuck || request.Prompt == WaitPrompt)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }

        if (request.Prompt == AskPrompt)
        {
            var allowed = await sink.ApproveAsync(new("Write", "file.txt"), cancellationToken).ConfigureAwait(false);
            sink.Text(OutputChannel.Answer, allowed ? "allowed"u8 : "denied"u8);
            return RunOutcome.Success;
        }

        sink.Text(OutputChannel.Answer, Encoding.UTF8.GetBytes(Answer(request.Prompt)));
        return RunOutcome.Success;
    }

    /// <summary>Creates the answer to a prompt.</summary>
    /// <param name="prompt">The prompt.</param>
    /// <returns>The answer.</returns>
    private static string Answer(string prompt)
    {
        if (prompt.Contains("# Result of", StringComparison.Ordinal) || prompt.Contains("# FAILED of", StringComparison.Ordinal))
        {
            return $"FINAL {prompt}";
        }

        var plan = prompt.IndexOf(PlanMark, StringComparison.Ordinal);
        return plan < 0 ? prompt : $"I will share this.\n```agentgrid\n{prompt[(plan + PlanMark.Length)..prompt.IndexOf('\n', plan)]}\n```";
    }
}
