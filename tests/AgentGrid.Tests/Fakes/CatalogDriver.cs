// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Plays the agents of one product. A test says how each of them answers, and sees who was asked.</summary>
internal sealed class CatalogDriver : IAgentDriver
{
    /// <summary>Does the work.</summary>
    private readonly FakeDriver _worker = new();

    /// <summary>Whether the agents are too slow to say everything about their models.</summary>
    private bool _isPartial;

    /// <inheritdoc/>
    public AgentKind Kind { get; init; } = AgentKind.Claude;

    /// <inheritdoc/>
    public string CommandName => "agentgrid-agent-that-is-not-installed";

    /// <summary>Gets the names of the agents that were asked for everything.</summary>
    public ConcurrentQueue<string> Probed { get; } = [];

    /// <summary>Gets the names of the agents that were only asked about their account.</summary>
    public ConcurrentQueue<string> Checked { get; } = [];

    /// <summary>Gets the requests the agents received.</summary>
    public ConcurrentQueue<RunRequest> Requests => _worker.Requests;

    /// <summary>Gets or sets the version of the agents.</summary>
    public string Version { get; set; } = "1.0.0";

    /// <summary>Gets or sets what happens before an agent says what it offers.</summary>
    public Func<AgentSpec, CancellationToken, Task> BeforeProbe { get; set; } = static (_, _) => Task.CompletedTask;

    /// <summary>Gets or sets what an agent says about its account.</summary>
    public Func<AgentSpec, CancellationToken, Task<AccountReport>> Account { get; set; } = static (_, _) => Task.FromResult(default(AccountReport));

    /// <summary>Gets the models of the agents.</summary>
    public ModelInfo[] Models { get; private set; } = [new(FakeDriver.Model, FakeDriver.Model, string.Empty, IsDefault: true, [])];

    /// <summary>Gets or sets which turns fail.</summary>
    public Func<RunRequest, RunOutcome> Outcome { get; set; } = static _ => RunOutcome.Success;

    /// <summary>Gets or sets the tokens that each turn takes.</summary>
    public RunUsage Usage { get; set; }

    /// <inheritdoc/>
    public async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        Probed.Enqueue(agent.Name);
        await BeforeProbe(agent, cancellationToken).ConfigureAwait(false);
        return new(agent.Id, agent.Kind, agent.Name, Version, string.Empty, Models, default) { IsPartial = _isPartial };
    }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        Checked.Enqueue(agent.Name);
        return Account(agent, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
    {
        var outcome = Outcome(request);
        if (outcome.Reason != RunFailure.None)
        {
            sink.Started();
            return outcome;
        }

        outcome = await _worker.RunAsync(agent, request, sink, cancellationToken).ConfigureAwait(false);
        sink.Usage(Usage);
        return outcome;
    }

    /// <summary>Changes the models of the agents.</summary>
    /// <param name="isPartial">Whether the agents are too slow to say everything about them.</param>
    /// <param name="models">The models.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Offer(bool isPartial, params ModelInfo[] models) => (_isPartial, Models) = (isPartial, models);

    /// <summary>Forgets who was asked.</summary>
    internal void Clear()
    {
        Probed.Clear();
        Checked.Clear();
    }
}
