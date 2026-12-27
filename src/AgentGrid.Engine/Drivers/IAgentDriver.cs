// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Speaks the protocol of one agent product. Drivers never write to the agent's own configuration.</summary>
internal interface IAgentDriver
{
    /// <summary>Gets the product.</summary>
    AgentKind Kind { get; }

    /// <summary>Gets the name of the executable to look for.</summary>
    string CommandName { get; }

    /// <summary>Gets a value indicating whether the agent works in the cloud of its maker. The owner adds such an agent by hand.</summary>
    bool IsCloud => false;

    /// <summary>Asks an installed agent for its version and models without starting a conversation.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>What the agent offers.</returns>
    Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken);

    /// <summary>Asks an installed agent only whether its account has usage left. Most agents do not say before they work.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The state of the account.</returns>
    Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken) => Task.FromResult(default(AccountReport));

    /// <summary>Runs one turn.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="request">The task.</param>
    /// <param name="sink">Receives progress.</param>
    /// <param name="cancellationToken">Stops the agent.</param>
    /// <returns>How the turn ended.</returns>
    Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken);
}
